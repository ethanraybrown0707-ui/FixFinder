using System.Collections.Immutable;
using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Flow;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Solver;

namespace FixFinder.Core.Analysis.Symbolic;

/// <summary>
/// The questions whose answers cannot be worked out - mode == "fast", event.ready, name.startsWith("a"). Asked twice with nothing
/// changed in between, such a question has the same answer both times, so a path keeps the answer it took until something the
/// question reads may have changed. Answers that cannot go together - mode is "fast" and mode is None - are never taken together.
/// </summary>
public sealed partial class SymbolicExecutor
{
    /// <summary>What a question asks of what it is about, which decides how its answer goes with others about the same.</summary>
    private enum Asks { Truth, Nothing, Equality, Type, Number, Other, GivenTheSame }

    /// <param name="About">What the question is about, as the IR writes it: a variable, or a field such as event.type.</param>
    /// <param name="With">What it is compared with, where that is a constant.</param>
    /// <param name="OfContents">Whether it reads what an object or a list holds, which code given the object may change.</param>
    private sealed record KeptAnswer(LinearTerm Answer, bool Whole, Asks Asks, string About, Expr? With, ImmutableHashSet<string> Variables, ImmutableHashSet<string> Fields,
        bool OfAnItem, bool OfContents, bool OfOutside)
    {
        /// <summary>For a question of which of two comes first, or whether they are the same: the sign, and the two as the IR writes them.</summary>
        public (BinaryOperator Sign, string First, string Second)? Compares { get; init; }

        /// <summary>Whether it asks with JavaScript's === which nothing something is.</summary>
        public bool Strictly { get; init; }

        /// <summary>For a number that is how many something holds, the variable that holds it: rows, of rows.length.</summary>
        public string? LengthOf { get; init; }
    }

    /// <summary>What working an expression out reads.</summary>
    private sealed class Reading
    {
        public HashSet<string> Variables { get; } = new(StringComparer.Ordinal);
        public HashSet<string> Fields { get; } = new(StringComparer.Ordinal);
        public bool AnItem { get; set; }
        public bool ACall { get; set; }
    }

    /// <summary>Calls that give the same answer to the same question, and change nothing.</summary>
    private static readonly HashSet<string> OnlyAnswering = new(StringComparer.Ordinal)
    {
        "equals", "Equals", "equalsIgnoreCase", "startsWith", "startswith", "StartsWith", "endsWith", "endswith", "EndsWith", "contains", "Contains", "includes",
        "containsKey", "ContainsKey", "has", "hasOwnProperty", "isEmpty", "IsEmpty", "isBlank", "isPresent", "size", "length", "len", "Count", "charAt", "get",
        "getOrDefault", "indexOf", "IndexOf", "trim", "Trim", "strip", "toLowerCase", "ToLower", "lower", "toUpperCase", "ToUpper", "upper", "isdigit", "isalpha",
        "isalnum", "isnumeric", "isupper", "islower", "isspace", "isDigit", "isLetter", "isLetterOrDigit", "isWhitespace", "IsDigit", "IsLetter", "IsWhiteSpace",
        "IsNullOrEmpty", "IsNullOrWhiteSpace", "isArray", "isNaN", "isInteger", "matches", "strcmp", "strncmp", "strcasecmp", "strncasecmp", "strlen", "memcmp",
        "HasPrefix", "HasSuffix", "EqualFold", "isinstance", "issubclass", "hasattr", "callable",
    };

    /// <summary>Calls that show what they are given and leave it as it was.</summary>
    private static readonly HashSet<string> OnlyShowing = new(StringComparer.Ordinal)
    {
        "print", "println", "printf", "puts", "log", "warn", "error", "info", "debug", "WriteLine", "Write", "Println", "Printf", "Print", "fprintf", "Fprintf",
        "str", "repr", "format", "String", "toString", "ToString",
    };

    /// <summary>The comparisons that stand in the program just as they are asked.</summary>
    private readonly HashSet<Expr> _asWritten = new(ReferenceEqualityComparer.Instance);

    private bool KeepsAnswers => !KeepsProofs && !IsBash;

    /// <summary>Whether working an expression out again gives the same until something it reads is changed, noting what it reads.</summary>
    private bool IsSteady(Expr expression, Reading reading)
    {
        switch (expression)
        {
            case Literal or Opaque { Constant: not null }:
                return true;

            case var held when VariableOf(held) is { } variable:
                reading.Variables.Add(variable);
                return !_volatile.Contains(variable);

            case Member member:
                reading.Fields.Add(member.MemberName);
                return IsSteady(member.Target, reading);

            case ElementAccess element:
                reading.AnItem = true;
                return IsSteady(element.Target, reading) && IsSteady(element.Key, reading);

            case Unary unary:
                return IsSteady(unary.Operand, reading);

            case Binary binary:
                return IsSteady(binary.Left, reading) && IsSteady(binary.Right, reading);

            case Cast cast:
                return IsSteady(cast.Value, reading);

            case Opaque { What: "typeof", Parts: [var asked] }:
                return IsSteady(asked, reading);

            case Call { Callee: Member { MemberName: var method, Target: var of } } call when OnlyAnswering.Contains(method):
                reading.ACall = true;
                return IsSteady(of, reading) && call.Arguments.All(argument => IsSteady(argument.Value, reading));

            case Call { Callee: Name { Identifier: var function } } call when OnlyAnswering.Contains(function):
                reading.ACall = true;
                return call.Arguments.All(argument => IsSteady(argument.Value, reading));

            default:
                return false;
        }
    }

    /// <summary>The answer the path keeps to a question it cannot work out, or null where the answer may differ the next time it is asked.</summary>
    private Condition? AnswerTo(Expr question, Path path)
    {
        if (!KeepsAnswers) return null;
        if (question is Binary { Left: Name } tested && AsTheProgramHasIt(tested.Left) is var written && !ReferenceEquals(written, tested.Left))
            question = tested with { Left = written };

        var turnedRound = question is Binary { Operator: BinaryOperator.NotEqual or BinaryOperator.IsNot or BinaryOperator.NotIn };
        var asked = question is Binary { Operator: var op } unlike && turnedRound
            ? unlike with { Operator = op switch { BinaryOperator.NotEqual => BinaryOperator.Equal, BinaryOperator.IsNot => BinaryOperator.Is, _ => BinaryOperator.In } }
            : question;

        if (asked is Binary test && ReferenceEquals(test, question) && test.Span != test.Right.Span) _asWritten.Add(test);

        Condition? answer;
        if (asked is Binary { Operator: BinaryOperator.Equal or BinaryOperator.Is } same && (IsNullLiteral(same.Left) || IsNullLiteral(same.Right)))
        {
            answer = IsNothing(IsNullLiteral(same.Right) ? same.Left : same.Right, (Literal)(IsNullLiteral(same.Right) ? same.Right : same.Left), same.Strict, path);
        }
        else
        {
            // An item of the function's own list is told apart in its own way: a way that turns on one is said as only possible.
            if (asked is ElementAccess { Target: var list } && VariableOf(list) is { } own && IsOwn(own) && InputName(own, path) is null) return null;
            answer = asked is Binary { Operator: BinaryOperator.Equal or BinaryOperator.Is } equality ? SameAs(equality, path) : Asked(asked, path, null);
        }

        return turnedRound ? answer?.Not() : answer;
    }

    /// <summary>What a switch goes by is held by the graph under a name of its own; the program knows it as what it wrote there, page.kind.</summary>
    private Expr AsTheProgramHasIt(Expr expression) =>
        expression is Name { Identifier: var name } && MadeNames.IsMade(name) && HeldByTheGraph.TryGetValue(name, out var written) && IsSteady(written, new Reading()) ? written : expression;

    /// <summary>Whether something is the same as something else: of a constant, one answer for each constant, of which only one can be so.</summary>
    private Condition? SameAs(Binary equality, Path path)
    {
        var (about, with) = IsConstant(equality.Right) ? (equality.Left, equality.Right) : IsConstant(equality.Left) ? (equality.Right, equality.Left) : (equality.Left, null);
        if (with is null || IsConstant(about)) return Asked(equality, path, null);

        var subject = Subject(about);
        var constant = $"`{Quote(with)}`";
        var words = new AnswerWords(subject, $"{subject} is {constant}", $"{subject} is not {constant}", constant)
        {
            Text = with is Literal { Kind: LiteralKind.Text, Value: string text } ? text : null,
            TypedAt = VariableOf(about) is { } variable && Read(variable, path) is SymText { TypedAt: { } line } ? line : null,
        };
        return Asked(equality, path, words, Asks.Equality, about, with);
    }

    /// <summary>Whether something is null, None or nil - which, asked with JavaScript's === or !==, is asked of null and of undefined apart.</summary>
    private Condition? IsNothing(Expr tested, Literal nothing, bool strictly, Path path)
    {
        var subject = Subject(tested);
        var word = Failures.Nothing(_language, nothing.Nothing);

        // JavaScript's == null and == undefined ask the same: whether it is either.
        if (!strictly) nothing = nothing with { Value = null };
        var asked = new Binary(tested.Span, BinaryOperator.Equal, tested, nothing) { Strict = strictly && _language == SourceLanguage.JavaScript };
        return Asked(asked, path, new AnswerWords(subject, $"{subject} is {word}", $"{subject} is not {word}", null), Asks.Nothing, tested, nothing);
    }

    private Condition? Asked(Expr question, Path path, AnswerWords? words, Asks asks = Asks.Other, Expr? about = null, Expr? with = null)
    {
        if (!KeepsAnswers) return null;
        if (Order(question) is var (sign, one, another) && AreTheSame(one, another, path)) return sign == BinaryOperator.Less ? Condition.False : Condition.True;
        if (question is Binary { Operator: BinaryOperator.Is, Left: var asked, Right: var other } && AreTheSame(IrText.Of(asked), IrText.Of(other), path)) return Condition.True;

        var key = KeyOf(question);
        if (!path.Answers.TryGetValue(key, out var kept))
        {
            var reading = new Reading();
            if (!IsSteady(question, reading)) return null;

            if (asks == Asks.Other && question is Member) (asks, about) = (Asks.Truth, question);
            var text = $"`{TextOf(question)}`";
            words ??= new AnswerWords(text, $"{text} is {TrueWord}", $"{text} is {FalseWord}", null);

            // Whether a variable is nothing is said by the path's own facts, so its answer says nothing of itself.
            var ofItself = asks == Asks.Nothing && VariableOf(about!) is not null;
            // The answer is 0 or 1, but is only ever asked whether it is 1 or more: bounds of its own would be work for nothing.
            var parameter = OnlyInput(reading, path);
            var bit = _symbols.NewAnswer(words with { Key = parameter is null ? null : key, Parameter = parameter }, ofItself ? SymbolOrigin.Derived : SymbolOrigin.Flag);
            kept = Kept(bit, whole: true, asks, about, with, reading) with { Compares = Order(question), Strictly = asks == Asks.Nothing && question is Binary { Strict: true } };
            Tie(kept, path);
            path.Answers = path.Answers.SetItem(key, kept);
        }

        return Condition.Of(Constraint.AtLeast(kept.Answer, 1));
    }

    /// <summary>A question as the program writes it, or, where the program asks it the other way round or as a case of a switch, as it would be written.</summary>
    private string TextOf(Expr question)
    {
        if (question is not Binary { Operator: BinaryOperator.Equal or BinaryOperator.Is or BinaryOperator.In } asked || _asWritten.Contains(asked)) return Quote(question);

        var sign = (asked.Operator, IsPowerShell) switch
        {
            (BinaryOperator.In, true) => "-in",
            (BinaryOperator.In, _) => "in",
            (BinaryOperator.Is, _) => "is",
            (_, true) => "-eq",
            _ => asked.Strict ? "===" : "==",
        };
        return $"{Quote(asked.Left)} {sign} {Quote(asked.Right)}";
    }

    private KeptAnswer Kept(LinearTerm answer, bool whole, Asks asks, Expr? about, Expr? with, Reading reading) => new(answer, whole, asks,
        about is null ? "" : VariableOf(about) ?? IrText.Of(about), with, [.. reading.Variables], [.. reading.Fields], reading.AnItem || reading.ACall,
        reading.Fields.Count > 0 || reading.AnItem || reading.ACall || asks == Asks.Other,
        about is not null && with is not null
            ? IrWalk.Within(about).Select(VariableOf).OfType<string>().Any(CanBeChangedOutside)
            : reading.Variables.Any(CanBeChangedOutside));

    private bool CanBeChangedOutside(string variable) => Addresses.Kept.Contains(variable) || !IsOwn(variable) && !char.IsUpper(variable[0]);

    /// <summary>The parameter a question is about, where it is about nothing else, so that two versions of the function that ask it ask the same.</summary>
    private string? OnlyInput(Reading reading, Path path)
    {
        if (reading.Fields.Count > 0 || reading.AnItem || reading.ACall) return null;

        var changeable = reading.Variables.Where(variable => IsOwn(variable) || !char.IsUpper(variable[0])).ToList();
        return changeable is [var only] ? InputName(only, path) : null;
    }

    /// <summary>What a question is kept under: a == b and b == a are one question, and so are a &lt; b and b &gt; a.</summary>
    private string KeyOf(Expr question)
    {
        if (question is not Binary { Left: var left, Right: var right } asked) return IrText.Of(question);

        var (first, second) = (WrittenAlike(left), WrittenAlike(right));
        var strictly = asked.Strict && (IsNullLiteral(left) || IsNullLiteral(right));
        return asked.Operator switch
        {
            BinaryOperator.Equal when string.CompareOrdinal(first, second) > 0 => $"{second} == {first}{(strictly ? " strictly" : "")}",
            BinaryOperator.Equal => $"{first} == {second}{(strictly ? " strictly" : "")}",
            BinaryOperator.Greater => $"{second} < {first}",
            BinaryOperator.GreaterOrEqual => $"{second} <= {first}",
            _ => IrText.Of(question),
        };
    }

    /// <summary>Java's case SMALL is what the rest of the program calls Kind.SMALL.</summary>
    private string WrittenAlike(Expr side) =>
        _language == SourceLanguage.Java && side is Member { MemberName: var name } && IsConstant(side) && CasesTogether.Any(cases => cases.Contains(name)) ? name : IrText.Of(side);

    /// <summary>A literal, or a name the function gives nothing: SMALL, Kind.Small.</summary>
    private bool IsConstant(Expr expression) => expression switch
    {
        Literal { Kind: not LiteralKind.Null } or Opaque { Constant: not null } => true,
        Unary { Operator: UnaryOperator.Negate, Operand: Literal } => true,
        Name { Identifier: var name } => !IsOwn(name) && !_volatile.Contains(name),
        Member { Target: Name or Member } member => FieldName(member) is null && IsConstant(member.Target) && RootOf(member) is [var first, ..] && char.IsUpper(first),
        _ => false,
    };

    private static string RootOf(Expr expression) => expression switch
    {
        Name name => name.Identifier.TrimStart('\\'),
        Member member => RootOf(member.Target),
        _ => "",
    };

    /// <summary>What a comparison asks, always with less than: a &gt; b is b &lt; a.</summary>
    private (BinaryOperator Sign, string First, string Second)? Order(Expr question) => question is not Binary { Left: var left, Right: var right } asked ? null : asked.Operator switch
    {
        BinaryOperator.Equal or BinaryOperator.Less or BinaryOperator.LessOrEqual => (asked.Operator, WrittenAlike(left), WrittenAlike(right)),
        BinaryOperator.Greater => (BinaryOperator.Less, WrittenAlike(right), WrittenAlike(left)),
        BinaryOperator.GreaterOrEqual => (BinaryOperator.LessOrEqual, WrittenAlike(right), WrittenAlike(left)),
        _ => null,
    };

    /// <summary>How the answers to two comparisons of the same two go together: a == b and a &lt; b are never both so, and a == b makes a &lt;= b so.</summary>
    private static Constraint? BetweenOrders(KeptAnswer one, KeptAnswer other)
    {
        if (one.Compares is not { } first || other.Compares is not { } second) return null;
        var theOtherWay = first.First == second.Second && first.Second == second.First;
        if (!theOtherWay && (first.First, first.Second) != (second.First, second.Second)) return null;

        return (first.Sign, second.Sign) switch
        {
            (BinaryOperator.Equal, BinaryOperator.Less) or (BinaryOperator.Less, BinaryOperator.Equal) => Constraint.AtMost(one.Answer + other.Answer, 1),
            (BinaryOperator.Equal, BinaryOperator.LessOrEqual) => Constraint.AtMost(one.Answer, other.Answer),
            (BinaryOperator.LessOrEqual, BinaryOperator.Equal) => Constraint.AtMost(other.Answer, one.Answer),
            (BinaryOperator.Less, BinaryOperator.LessOrEqual) => theOtherWay ? Constraint.AtMost(one.Answer + other.Answer, 1) : Constraint.AtMost(one.Answer, other.Answer),
            (BinaryOperator.LessOrEqual, BinaryOperator.Less) => theOtherWay ? Constraint.AtMost(one.Answer + other.Answer, 1) : Constraint.AtMost(other.Answer, one.Answer),
            (BinaryOperator.Less, BinaryOperator.Less) when theOtherWay => Constraint.AtMost(one.Answer + other.Answer, 1),
            _ => null,
        };
    }

    /// <summary>
    /// After temp = root.first, or kind = page.kind, what the path has answered about the one is as true of the other: where
    /// root.first is not None, neither is temp.
    /// </summary>
    private void AnswersComeWith(Expr source, string name, Path path)
    {
        if (!KeepsAnswers || path.Answers.IsEmpty && path.Truths.IsEmpty && path.OfTypes.IsEmpty || _volatile.Contains(name)) return;

        var from = VariableOf(source);
        if (from == name || !IsSteady(source, new Reading())) return;

        foreach (var kept in AnswersAbout(from ?? IrText.Of(source), path).ToList())
        {
            if (kept.With is { } with)
            {
                var asked = new Binary(source.Span, BinaryOperator.Equal, new Name(source.Span, name), with) { Strict = kept.Strictly };
                path.Answers = path.Answers.SetItem(KeyOf(asked), kept with
                {
                    About = name, Variables = [name], Fields = [], OfAnItem = false, OfContents = false, OfOutside = CanBeChangedOutside(name), Compares = Order(asked),
                });
            }
            else if (kept.Asks == Asks.Truth)
            {
                path.Truths = path.Truths.SetItem(name, kept.Answer);
            }
        }

        if (from is not null)
            foreach (var ((variable, type), answer) in path.OfTypes)
                if (variable == from) path.OfTypes = path.OfTypes.SetItem((name, type), answer);
    }

    private IReadOnlySet<string>? _comparedWithAnother;

    /// <summary>The variables the function compares with something that is no constant: at and least, for at->data &lt; least->data.</summary>
    private IReadOnlySet<string> ComparedWithAnother => _comparedWithAnother ??= _graph.Blocks.Select(block => block.Terminator).OfType<Branch>()
        .SelectMany(branch => IrWalk.Within(branch.Condition)).OfType<Binary>()
        .Where(asked => asked is { Left: not Literal, Right: not Literal } && (Order(asked) is not null || asked.Operator is BinaryOperator.NotEqual or BinaryOperator.Is or BinaryOperator.IsNot))
        .SelectMany(IrWalk.Names).ToHashSet(StringComparer.Ordinal);

    private IReadOnlySet<string>? _askedOfByAnotherName;

    /// <summary>The variables given to another that a test asks about: one, where chosen = one; is followed by if (chosen == null).</summary>
    private IReadOnlySet<string> AskedOfByAnotherName => _askedOfByAnotherName ??= !KeepsAnswers
        ? new HashSet<string>()
        : _graph.Blocks.SelectMany(block => block.Instructions).Select(instruction => instruction switch
            {
                AssignInstruction { Target: Name { Identifier: var name }, Value: Name { Identifier: var given } } when AskedAbout.Contains(name) => given,

                // C's and JavaScript's chosen = one; is a value worked out, that gives chosen its own on the way.
                EvaluateInstruction { Value: AssignValue { Target: Name { Identifier: var name }, Value: Name { Identifier: var given } } } when AskedAbout.Contains(name) => given,
                _ => null,
            }).OfType<string>().ToHashSet(StringComparer.Ordinal);

    private IReadOnlySet<string>? _askedAbout;

    private IReadOnlySet<string> AskedAbout => _askedAbout ??= _graph.Blocks.Select(block => block.Terminator).OfType<Branch>().SelectMany(test => IrWalk.Names(test.Condition)).ToHashSet(StringComparer.Ordinal);

    /// <summary>What the path was found to turn on that says something of a variable, which has another value from here: a loop's next round.</summary>
    private static void ForgetFactsOf(string variable, Path path)
    {
        if (!path.Facts.IsEmpty && !path.NullParameters.Contains(variable)) path.Facts = path.Facts.RemoveAll(fact => IsAbout(fact, IrText.AsWritten(variable)));
    }

    private static bool IsAbout(string fact, string variable)
    {
        for (var at = fact.IndexOf(variable, StringComparison.Ordinal); at >= 0; at = fact.IndexOf(variable, at + 1, StringComparison.Ordinal))
            if ((at == 0 || !IsOfAName(fact[at - 1])) && (at + variable.Length == fact.Length || !IsOfAName(fact[at + variable.Length]))) return true;
        return false;
    }

    private static bool IsOfAName(char letter) => char.IsLetterOrDigit(letter) || letter == '_';

    /// <summary>
    /// After at = head the two are the same, and at the same as whatever head was, until something is given another value: so
    /// <c>if (at == head)</c> goes one way only.
    /// </summary>
    private void IsNowTheSameAs(Expr source, string name, Path path)
    {
        source = SameThings.InTheEnd(source);
        var reading = new Reading();
        if (!KeepsAnswers || !ComparedWithAnother.Contains(name) || _volatile.Contains(name) || source is not (Name or Member) || !IsSteady(source, reading) || reading.Variables.Contains(name)) return;

        var from = WrittenAlike(source);
        var variables = reading.Variables.Append(name).ToImmutableHashSet(StringComparer.Ordinal);
        path.Answers = path.Answers.SetItem($"{name} is {from}", new KeptAnswer(LinearTerm.Of(Rational.One), true, Asks.GivenTheSame, "", null, variables, [.. reading.Fields], false, reading.Fields.Count > 0,
            variables.Any(CanBeChangedOutside)) { Compares = (BinaryOperator.Equal, name, from) });
    }

    private static bool AreTheSame(string one, string other, Path path) =>
        SameThings.AreTheSame(one, other, path.Answers.Values.Where(kept => kept.Asks == Asks.GivenTheSame).Select(kept => (kept.Compares!.Value.First, kept.Compares.Value.Second)).ToList());

    /// <summary>What an answer newly kept says of the others about the same, and they of it.</summary>
    private void Tie(KeptAnswer made, Path path)
    {
        if (made.Asks != Asks.Other)
        {
            foreach (var other in AnswersAbout(made.About, path))
                if (Between(made, other) is { } tie) path.Constraints = path.Constraints.Add(tie);
            foreach (var other in path.Answers.Values.Where(other => other.Asks == Asks.Other))
                if (BetweenOrders(made, other) is { } tie) path.Constraints = path.Constraints.Add(tie);
            if (made.Asks == Asks.Equality && OneOfItsCases(made, path) is { } oneOfThem) path.Constraints = path.Constraints.Add(oneOfThem);
            return;
        }

        // Two questions that read the same - name in short, name in long - may be tied in a way nothing here shows, so a way that
        // turns on both is not one the program is sure to take.
        foreach (var other in path.Answers.Values.Where(other => other.Asks != Asks.GivenTheSame && other.Variables.Overlaps(made.Variables.Where(IsOwn))).ToList())
        {
            if (BetweenOrders(made, other) is { } tie) path.Constraints = path.Constraints.Add(tie);
            else path.OutsideDecided = true;
        }
    }

    /// <summary>
    /// Once an enum has been asked whether it is each of its cases, one answer is yes - or it is null, where it may be: a Java switch
    /// on null fails before it asks anything, and a type in PHP or Python that does not say null leaves none.
    /// </summary>
    private Constraint? OneOfItsCases(KeptAnswer made, Path path)
    {
        if (!_declared.TryGetValue(made.About, out var type) || EnumCases.Count == 0) return null;
        var name = Ir.EnumCases.LastPart(type.Name);
        if (!EnumCases.TryGetValue(name, out var cases)) return null;

        var answers = new Dictionary<string, LinearTerm>(StringComparer.Ordinal);
        foreach (var asked in AnswersAbout(made.About, path).Where(asked => asked.Asks == Asks.Equality).Append(made))
            if (Ir.EnumCases.CaseIn(asked.With!, name) is { } named && cases.Contains(named)) answers[named] = asked.Answer;
        if (answers.Count < cases.Count) return null;

        var any = answers.Values.Aggregate((sum, answer) => sum + answer);
        var mayBeNull = _language == SourceLanguage.Java ? !SwitchedOnWithoutNull.Contains(made.About) : type.Nullable;
        if (!mayBeNull) return Constraint.AtLeast(any, 1);

        var nothing = AnswersAbout(made.About, path).Where(asked => asked.Asks == Asks.Nothing).Select(asked => (LinearTerm?)asked.Answer).FirstOrDefault();
        return nothing is { } isNull ? Constraint.AtLeast(any + isNull, 1) : null;
    }

    private HashSet<string>? _switchedOnWithoutNull;

    /// <summary>The variables a switch goes by that has no case for null, where the function asks after them nowhere else but in that one switch.</summary>
    private HashSet<string> SwitchedOnWithoutNull => _switchedOnWithoutNull ??= FindSwitchedOnWithoutNull();

    private HashSet<string> FindSwitchedOnWithoutNull()
    {
        var switches = IrWalk.Statements(_graph.Function.Body).OfType<Switch>().Where(choice => choice.Subject is Name).ToList();
        var asked = _graph.Blocks.Select(block => block.Terminator).OfType<Branch>().Where(branch => !branch.TestsACase)
            .SelectMany(branch => IrWalk.Names(branch.Condition)).ToHashSet(StringComparer.Ordinal);
        return switches.GroupBy(choice => ((Name)choice.Subject).Identifier, StringComparer.Ordinal)
            .Where(goingBy => !asked.Contains(goingBy.Key) && goingBy.All(choice => !choice.Cases.SelectMany(each => each.Labels).Any(IsNullLiteral)))
            .Select(goingBy => goingBy.Key).ToHashSet(StringComparer.Ordinal);
    }

    private IEnumerable<KeptAnswer> AnswersAbout(string about, Path path)
    {
        KeptAnswer Plain(LinearTerm answer, Asks asks) => new(answer, true, asks, about, null, [], [], false, false, false);

        foreach (var kept in path.Answers.Values)
            if (kept.About == about && kept.Asks is not (Asks.Other or Asks.Number or Asks.GivenTheSame)) yield return kept;
        if (path.Truths.TryGetValue(about, out var truth)) yield return Plain(truth, Asks.Truth);
        foreach (var ((variable, _), answer) in path.OfTypes)
            if (variable == about) yield return Plain(answer, Asks.Type);
    }

    private Constraint? Between(KeptAnswer one, KeptAnswer other)
    {
        if (one.Asks > other.Asks) (one, other) = (other, one);
        var notBoth = Constraint.AtMost(one.Answer + other.Answer, 1);

        return (one.Asks, other.Asks) switch
        {
            // A pointer is true exactly when it is not NULL.
            (Asks.Truth, Asks.Nothing) => DeclaredPointers.Contains(one.About) ? Constraint.Same(one.Answer + other.Answer, 1) : notBoth,
            (Asks.Truth, Asks.Equality) => IsTrue(other.With!) switch { true => Constraint.AtMost(other.Answer, one.Answer), false => notBoth, null => null },
            // What is null, asked with ===, is nothing asked with ==, too.
            (Asks.Nothing, Asks.Nothing) when one.Strictly != other.Strictly =>
                one.Strictly ? Constraint.AtMost(one.Answer, other.Answer) : Constraint.AtMost(other.Answer, one.Answer),
            (Asks.Nothing, Asks.Nothing) => (one.With, other.With) is (Literal a, Literal b) && Nothings.AreDifferent(a.Nothing, b.Nothing) ? notBoth : null,
            (Asks.Nothing, Asks.Equality or Asks.Type) => notBoth,
            (Asks.Equality, Asks.Equality) => AreDifferent(one.With!, other.With!) ? notBoth : null,
            _ => null,
        };
    }

    /// <summary>
    /// Adds how each question was answered to what a witness says. Of the constants something was compared with, the one it is
    /// says all there is to say; where it is none of them, they are named together.
    /// </summary>
    internal static void AnswerWordsIn(List<string> facts, IReadOnlyList<AnswerWords> yes, IReadOnlyList<AnswerWords> no)
    {
        foreach (var words in yes)
        {
            if (words.Constant is not null) facts.RemoveAll(fact => fact.StartsWith($"{words.About} has ", StringComparison.Ordinal));
            if (!facts.Contains(words.WhenSo)) facts.Add(words.WhenSo);
        }

        foreach (var about in no.GroupBy(words => (words.About, Compared: words.Constant is not null)))
        {
            if (!about.Key.Compared) facts.AddRange(about.Select(words => words.WhenNot).Distinct().Where(fact => !facts.Contains(fact)));
            else if (!yes.Any(words => words.About == about.Key.About && words.Constant is not null))
            {
                var constants = about.Select(words => words.Constant).Distinct().ToList();
                facts.Add($"{about.Key.About} is not {(constants.Count == 1 ? constants[0] : $"{string.Join(", ", constants[..^1])} or {constants[^1]}")}");
            }
        }
    }

    /// <summary>Whether a constant is true where a test asks after its truth. Null where it is not known.</summary>
    private bool? IsTrue(Expr constant) => constant switch
    {
        Literal { Kind: LiteralKind.Boolean, Value: bool value } => value,
        Literal { Kind: LiteralKind.Text, Value: string text } => text.Length > 0 && !(IsPhp && text == "0"),
        Member when IsPython => true,
        _ => null,
    };

    /// <summary>Whether two constants are certainly not the same.</summary>
    private bool AreDifferent(Expr one, Expr other)
    {
        if (one is Literal first && other is Literal second)
        {
            if (first.Kind != second.Kind || first.Kind == LiteralKind.Null) return false;
            if (first.Value is not string a || second.Value is not string b) return !Equals(first.Value, second.Value);
            return IsPowerShell ? !string.Equals(a, b, StringComparison.OrdinalIgnoreCase) : a != b && !(IsPhp && StartsLikeANumber(a) && StartsLikeANumber(b));
        }

        var (left, right) = (WrittenAlike(one), WrittenAlike(other));
        if (left == right) return false;

        // Kind.Small and Kind.Large; and SMALL and LARGE where one switch has a case for each, as no switch may have one twice.
        return (one, other) is (Member { Target: var kind }, Member { Target: var otherKind }) && IrText.Of(kind) == IrText.Of(otherKind) ||
            one is Opaque { Constant: var ofOne } && other is Opaque { Constant: var ofOther } && ofOne?.Split("::") is [var type, _] && ofOther?.Split("::") is [var otherType, _] && type == otherType ||
            CasesTogether.Any(cases => cases.Contains(left) && cases.Contains(right));
    }

    private IReadOnlyList<HashSet<string>>? _casesTogether;

    /// <summary>For each switch of the function, what it has a case for, in the languages that keep a switch from having the same case twice.</summary>
    private IReadOnlyList<HashSet<string>> CasesTogether => _casesTogether ??=
        _language is SourceLanguage.C or SourceLanguage.Cpp or SourceLanguage.CSharp or SourceLanguage.Java or SourceLanguage.Go
            ? IrWalk.Statements(_graph.Function.Body).OfType<Switch>().Select(choice => choice.Cases.SelectMany(option => option.Labels).Where(IsConstant).Select(IrText.Of).ToHashSet(StringComparer.Ordinal)).ToList()
            : [];

    /// <summary>The number a field, an item or an answer was taken to be before, where nothing it reads has changed since.</summary>
    private SymNumber? NumberKept(Expr source, Path path) =>
        KeepsAnswers && source is Member or ElementAccess or Call && path.Answers.TryGetValue(NumberKey(source), out var kept) ? new SymNumber(kept.Answer, kept.Whole) : null;

    private void KeepNumber(Expr source, SymNumber made, Path path)
    {
        var reading = new Reading();
        if (!KeepsAnswers || source is not (Member or ElementAccess or Call) || !IsSteady(source, reading)) return;

        // Tested for truth before it was known to be a number: where it was true it is not 0, and where it was not it is.
        if (path.Answers.TryGetValue(KeyOf(source), out var truth))
        {
            var isTrue = Constraint.AtLeast(truth.Answer, 1);
            if (path.Constraints.Contains(isTrue)) path.Constraints = path.Constraints.Add(Constraint.Different(made.Term, 0));
            else if (path.Constraints.Contains(isTrue.Negated())) path.Constraints = path.Constraints.Add(Constraint.Same(made.Term, 0));
        }

        path.Answers = path.Answers.SetItem(NumberKey(source), Kept(made.Term, made.Whole, Asks.Number, source, null, reading) with
        {
            LengthOf = IsHowManyThereAre(source) && ((source as Member) ?? (source as Call)?.Callee as Member) is { } asked ? VariableOf(asked.Target) : null,
        });
    }

    /// <summary>
    /// What the program was told when it asked how many items a variable holds, before anything showed the variable to be a
    /// collection: rows.length found to be over 0, and rows then gone through, are one list with one length.
    /// </summary>
    private LinearTerm? LengthAskedFor(string? variable, Path path) => variable is null ? null : path.Answers.Values.FirstOrDefault(kept => kept.LengthOf == variable)?.Answer;

    private static string NumberKey(Expr source) => $"{IrText.Of(source)} as a number";

    /// <summary>A true or false that is not known, kept in a variable: the variable holds the one answer however often it is tested.</summary>
    private SymTruth OneAnswer(string variable, Expr? source, Path path)
    {
        if (source is not null && AnswerTo(source, path) is { } kept) return new SymTruth(kept);

        var bit = _symbols.New(Named(variable), SymbolOrigin.Flag);
        path.Constraints = path.Constraints.AddRange([Constraint.AtLeast(bit, 0), Constraint.AtMost(bit, 1)]);
        return new SymTruth(Condition.Of(Constraint.AtLeast(bit, 1)));
    }

    // ---- What makes an answer one the program may no longer give ----

    private static void ForgetAnswers(Path path, Func<KeptAnswer, bool> isTouched)
    {
        if (!path.Answers.IsEmpty) path.Answers = path.Answers.RemoveRange(path.Answers.Where(each => isTouched(each.Value)).Select(each => each.Key));
    }

    /// <summary>Code given an object, or run on it, may change what it holds.</summary>
    private static void ForgetWhatItMayChange(Call call, Path path)
    {
        if (path.Answers.IsEmpty || call.CalleeName is { } name && (OnlyAnswering.Contains(name) || OnlyShowing.Contains(name))) return;

        var given = (call.Callee is Member { Target: var of } ? IrWalk.Names(of) : []).Concat(call.Arguments.SelectMany(argument => IrWalk.Names(argument.Value)))
            .ToHashSet(StringComparer.Ordinal);
        ForgetAnswers(path, answer => answer.OfContents && answer.Variables.Overlaps(given));
    }

    /// <summary>Something is written into an object, a list, or where a pointer points.</summary>
    private void ForgetWrittenOver(Expr target, Path path)
    {
        ForgetAnswers(path, target switch
        {
            Member member => answer => answer.Fields.Contains(member.MemberName),
            ElementAccess => answer => answer.OfAnItem,
            _ => answer => answer.OfContents,
        });

        // struct point to = from; to.x = 3; - and the two are no longer the same.
        if (SameThings.HolderOf(target) is { } holder && SameThings.MayHoldACopy(holder, _language, _declared))
            ForgetAnswers(path, answer => answer.Asks == Asks.GivenTheSame && answer.Variables.Contains(holder));
    }
}
