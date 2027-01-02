using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Frontends;

internal sealed partial class SwiftParser
{
    /// <summary>A whole expression: values with signs between them, put together as tightly as each sign binds.</summary>
    private SwiftExpr Expression() => Nested(() =>
    {
        var values = new List<SwiftExpr> { Operand() };
        var between = new List<string>();
        var middles = new List<SwiftExpr?>();

        while (true)
        {
            if (Now.Kind == SwiftTokenKind.Sign && StandsBetween())
            {
                if (Now.Text == "?")
                {
                    _at++;
                    var middle = Inside(Expression, _stopsAtABrace);
                    Need(":");
                    between.Add("?");
                    middles.Add(middle);
                    values.Add(Operand());
                    continue;
                }

                // = and += between the sides of an assignment; == and the rest between two values.
                var sign = Take().Text;
                between.Add(sign);
                middles.Add(null);
                values.Add(Operand());
                continue;
            }

            if (IsWord("is") || IsWord("as"))
            {
                var word = Take().Text;
                if (word == "as" && Now.LeftBound && (TakeSign("?") || TakeSign("!"))) word += Before.Text;
                var type = Type();
                between.Add(word);
                middles.Add(null);
                values.Add(new SwiftTypeValue(type.Span, type));
                continue;
            }

            if (IsSign("->") || (IsWord("throws") || IsWord("async") || IsWord("rethrows")) && !Now.OnNewLine && (IsSign(Ahead(), "->") || IsWord(Ahead(), "throws")))
            {
                while (!IsSign("->")) _at++;
                _at++;
                between.Add("->");
                middles.Add(null);
                values.Add(Operand());
                continue;
            }

            break;
        }

        return values.Count == 1 ? values[0] : _signs.Joined(values, between, (left, at, right) => Put(left, between[at], middles[at], right));
    });

    private static SourceSpan Across(SourceSpan first, SourceSpan last) => first with { EndLine = last.EndLine, EndColumn = last.EndColumn };

    private static SwiftExpr Put(SwiftExpr left, string sign, SwiftExpr? middle, SwiftExpr right)
    {
        var span = Across(left.Span, right.Span);

        // try and await cover all that stands to the right of them: try? read() ?? 0 is try? (read() ?? 0).
        if (left is SwiftTry tried) return new SwiftTry(span, tried.How, Put(tried.Value, sign, middle, right));
        if (left is SwiftWorded { Word: "await" or "unsafe" } waited) return new SwiftWorded(span, waited.Word, Put(waited.Value, sign, middle, right));

        return sign switch
        {
            "?" => new SwiftChoice(span, left, middle!, right),
            "is" => new SwiftTypeTest(span, left, ((SwiftTypeValue)right).Type),
            "as" or "as?" or "as!" => new SwiftCast(span, left, ((SwiftTypeValue)right).Type, sign),
            _ => new SwiftBinary(span, sign, left, right),
        };
    }

    /// <summary>Whether the sign here stands between two values: with space on both sides of it or on neither.</summary>
    private bool StandsBetween()
    {
        var token = Now;
        if (token.Text is "(" or ")" or "[" or "]" or "{" or "}" or "," or ";" or ":" or "@" or "\\" or "." or "->" || token.Text[0] == '#') return false;
        if (token.Text == "=") return !_isAPattern;
        if (token.Text == "?") return !token.LeftBound;
        return token.IsBetween;
    }

    // ---- One value, with what stands right before it ----

    private SwiftExpr Operand() => Nested<SwiftExpr>(() =>
    {
        var first = Now;
        if (first.Kind == SwiftTokenKind.Name && !first.IsQuoted)
        {
            switch (first.Text)
            {
                case "try":
                    _at++;
                    var how = Now.LeftBound && (TakeSign("?") || TakeSign("!")) ? "try" + Before.Text : "try";
                    var tried = Operand();
                    return new SwiftTry(SpanFrom(first), how, tried);

                case "await" when StartsAValue(Ahead()) || IsAnySign(Ahead()) && !Ahead().OnNewLine && !Ahead().IsBetween && Ahead().RightBound:
                    _at++;
                    var waited = Operand();
                    return new SwiftWorded(SpanFrom(first), "await", waited);

                case "unsafe" when StartsAValue(Ahead()) || IsAnySign(Ahead()) && !Ahead().OnNewLine && !Ahead().IsBetween && Ahead().RightBound:
                    _at++;
                    var trusted = Operand();
                    return new SwiftWorded(SpanFrom(first), "unsafe", trusted);

                case "consume" or "copy" or "borrow" when !Ahead().OnNewLine && Ahead().Kind == SwiftTokenKind.Name && !IsWord(Ahead(), "in") && !IsWord(Ahead(), "as") && !IsWord(Ahead(), "is"):
                    _at++;
                    var moved = Operand();
                    return new SwiftWorded(SpanFrom(first), first.Text, moved);

                case "if" or "switch" or "do" when !_isAPattern:
                    return StatementWithAValue();

                case "let" or "var" when _isAPattern:
                    _at++;
                    var named = AsAPattern(Expression(), first.Text == "var");
                    return new SwiftPatternValue(SpanFrom(first), named);

                case "is" when _isAPattern:
                    _at++;
                    var type = Type();
                    return new SwiftPatternValue(SpanFrom(first), new SwiftOfType(SpanFrom(first), null, type));

                case "any" or "some" when Ahead().Kind == SwiftTokenKind.Name && !Ahead().OnNewLine && !IsWord(Ahead(), "in") && !IsWord(Ahead(), "as") && !IsWord(Ahead(), "is"):
                    var written = Type();
                    return After(new SwiftTypeValue(written.Span, written));
            }
        }

        if (first.Kind == SwiftTokenKind.Sign)
        {
            if (first.Text == "@")
            {
                var written = Type();
                return After(new SwiftTypeValue(written.Span, written));
            }

            if (first.Text == "\\") return After(KeyPath());

            // A sign by itself is the function it stands for: reduce(0, +), sorted(by: <).
            if (IsAnySign(first) && (IsSign(Ahead(), ")") || IsSign(Ahead(), ",") || IsSign(Ahead(), "]")) && first.Text != ".")
            {
                _at++;
                return new SwiftName(SpanOf(first), first.Text);
            }

            if (IsAnySign(first) && first.Text is not ("." or "=" or "->"))
            {
                _at++;
                var operand = Operand();
                return new SwiftPrefix(SpanFrom(first), first.Text, operand);
            }
        }

        return After(Primary());
    });

    /// <summary>Whether it is a sign made of Swift's own sign letters, and no bracket, comma or colon.</summary>
    private static bool IsAnySign(SwiftToken token) => token.Kind == SwiftTokenKind.Sign && token.Text[0] is not ('(' or ')' or '[' or ']' or '{' or '}' or ',' or ';' or ':' or '@' or '\\' or '#');

    private static bool StartsAValue(SwiftToken token) =>
        !token.OnNewLine && (token.Kind is SwiftTokenKind.Name && !(IsWord(token, "in") || IsWord(token, "is") || IsWord(token, "as")) || token.Kind is SwiftTokenKind.Text or SwiftTokenKind.Whole or SwiftTokenKind.Real || IsSign(token, "(") || IsSign(token, "[") || IsSign(token, ".") || IsSign(token, "{") || IsSign(token, "\\") || token.Text is ['#', ..]);

    private SwiftExpr Primary()
    {
        var first = Now;
        var span = SpanOf(first);
        switch (first.Kind)
        {
            case SwiftTokenKind.Whole:
                _at++;
                return new SwiftConstant(span, LiteralKind.Integer, first.Value, first.Text);

            case SwiftTokenKind.Real:
                _at++;
                return new SwiftConstant(span, LiteralKind.Real, first.Value, first.Text);

            case SwiftTokenKind.Text:
                _at++;
                return new SwiftText(span, [.. first.Pieces.Select(piece => new SwiftTextPart(piece.Text, piece.Put is { } put ? PutIn(put) : null))]);

            case SwiftTokenKind.Pattern:
                _at++;
                return new SwiftRegex(span, first.Text);

            case SwiftTokenKind.Name when !first.IsQuoted && first.Text is "true" or "false" or "nil":
                _at++;
                return first.Text == "nil" ? new SwiftConstant(span, LiteralKind.Null, null, first.Text) : new SwiftConstant(span, LiteralKind.Boolean, first.Text == "true", first.Text);

            case SwiftTokenKind.Name when IsName(first) || first.Text is "self" or "super" or "Self" or "Any" or "init":
                return Named();

            case SwiftTokenKind.Sign when first.Text == ".":
                _at++;
                var word = Now.Kind == SwiftTokenKind.Name ? Take() : throw Unexpected("a name");
                return new SwiftImplicit(SpanFrom(first), word.Text);

            case SwiftTokenKind.Sign when first.Text == "(":
                _at++;
                var items = Inside(() => Arguments(")"));
                return new SwiftTuple(SpanFrom(first), items);

            case SwiftTokenKind.Sign when first.Text == "[":
                return Collection();

            case SwiftTokenKind.Sign when first.Text == "{":
                return Closure();

            case SwiftTokenKind.Sign when first.Text[0] == '#':
                _at++;
                if (StartsWithSign('<') && EndOfTypes(_at) >= 0) TypeArguments();
                IReadOnlyList<SwiftArgument> given = [];
                if (IsSign("(") && !Now.OnNewLine)
                {
                    _at++;
                    given = Inside(() => first.Text is "#selector" or "#keyPath" or "#externalMacro" ? SkippedArguments() : Arguments(")"));
                }

                if (IsSign("{") && !_stopsAtABrace && !Now.OnNewLine) given = [.. given, .. Closures()];
                return new SwiftMacro(SpanFrom(first), first.Text[1..], given);

            default:
                throw Unexpected("a value");
        }
    }

    private List<SwiftArgument> SkippedArguments()
    {
        _at = PastTheBracketAt(_at - 1);
        return [];
    }

    private SwiftExpr Named()
    {
        var first = Take();
        while (IsSign("::") && Ahead().Kind == SwiftTokenKind.Name)
        {
            _at++;
            first = Take();
        }

        var labels = LabelsAhead();
        if (labels is not null) _at = PastTheBracketAt(_at);
        var types = labels is null && StartsWithSign('<') && EndOfTypes(_at) >= 0 ? TypeArguments() : null;
        return new SwiftName(SpanFrom(first), first.Text, labels, types);
    }

    /// <summary>The labels of a function named in full, where that is what stands here: (name:to:), and (_:).</summary>
    private List<string>? LabelsAhead()
    {
        if (!IsSign("(") || Ahead().Kind != SwiftTokenKind.Name || !IsSign(Ahead(2), ":")) return null;

        var labels = new List<string>();
        for (var at = _at + 1; at + 1 < _tokens.Count; at += 2)
        {
            if (IsSign(_tokens[at], ")")) return labels;
            if (_tokens[at].Kind != SwiftTokenKind.Name || !IsSign(_tokens[at + 1], ":")) return null;
            labels.Add(_tokens[at].Text);
        }

        return null;
    }

    /// <summary>What \( ) puts into a text, read by a parser of its own from the tokens the text holds.</summary>
    private IReadOnlyList<SwiftArgument> PutIn(IReadOnlyList<SwiftToken> tokens)
    {
        var inner = new SwiftParser(_file, tokens, _mayBeAnything, _signs) { _depth = _depth + 1 };
        var put = inner.Arguments(null);
        return put;
    }

    /// <summary>What a call is handed, what brackets group, or what [ ] asks for.</summary>
    /// <param name="closes">The bracket it ends with, or null for a text's, which ends where its tokens do.</param>
    private List<SwiftArgument> Arguments(string? closes)
    {
        var arguments = new List<SwiftArgument>();
        bool IsClosed() => closes is null ? Now.Kind == SwiftTokenKind.End : IsSign(closes);
        while (!IsClosed())
        {
            string? label = null;
            if (Now.Kind == SwiftTokenKind.Name && IsSign(Ahead(), ":")) (label, _at) = (Now.Text, _at + 2);
            arguments.Add(new SwiftArgument(label == "_" ? null : label, Expression()));
            if (!TakeSign(",")) break;
        }

        if (closes is null)
        {
            if (Now.Kind != SwiftTokenKind.End) throw Unexpected("')'");
        }
        else Need(closes);

        return arguments;
    }

    private SwiftExpr Collection()
    {
        var first = Now;
        Need("[");

        // [3 of Int] is a type, and [:] a dictionary with nothing in it.
        if (IsSign("]"))
        {
            _at++;
            return new SwiftList(SpanFrom(first), []);
        }

        if (IsSign(":") && IsSign(Ahead(), "]"))
        {
            _at += 2;
            return new SwiftMap(SpanFrom(first), []);
        }

        return Inside<SwiftExpr>(() =>
        {
            var one = Expression();
            if (!IsSign(":"))
            {
                var items = new List<SwiftExpr> { one };
                while (TakeSign(",") && !IsSign("]")) items.Add(Expression());
                Need("]");
                return new SwiftList(SpanFrom(first), items);
            }

            _at++;
            var pairs = new List<(SwiftExpr Key, SwiftExpr Value)> { (one, Expression()) };
            while (TakeSign(",") && !IsSign("]"))
            {
                var key = Expression();
                Need(":");
                pairs.Add((key, Expression()));
            }

            Need("]");
            return new SwiftMap(SpanFrom(first), pairs);
        }, isAPattern: false);
    }

    private SwiftExpr KeyPath()
    {
        var (first, from) = (Now, _at);
        Need("\\");
        if (!IsSign(".")) TypeWithoutWords();
        while (true)
        {
            if (IsSign(".") && (Ahead().Kind == SwiftTokenKind.Name || Ahead().Kind == SwiftTokenKind.Whole)) _at += 2;
            else if (IsSign("[") && !Now.OnNewLine || IsSign(".") && IsSign(Ahead(), "["))
            {
                if (IsSign(".")) _at++;
                _at = PastTheBracketAt(_at);
            }
            else if (Now.LeftBound && !Now.OnNewLine && (IsSign("?") || IsSign("!"))) _at++;
            else if (IsSign("(") && Now.LeftBound && LabelsAhead() is not null) _at = PastTheBracketAt(_at);
            else break;
        }

        return new SwiftKeyPath(SpanFrom(first), Written(from, _at));
    }

    // ---- What stands after a value ----

    private SwiftExpr After(SwiftExpr value)
    {
        while (true)
        {
            var span = value.Span;
            if (IsSign("."))
            {
                // total. at a line's end goes on with the next one, as a . that starts a line goes on with the one before.
                if (Ahead().Kind is not (SwiftTokenKind.Name or SwiftTokenKind.Whole)) throw new CannotRead(Now.Line, $"Axiom expected a name after the '.' and met '{Shortened(Ahead().Text)}'");
                _at++;
                var name = Take();
                var labels = LabelsAhead();
                if (labels is not null) _at = PastTheBracketAt(_at);
                var types = labels is null && StartsWithSign('<') && EndOfTypes(_at) >= 0 ? TypeArguments() : null;
                value = new SwiftDot(SpanFrom(span), value, name.Text, labels, types);
            }
            else if (IsSign("(") && !Now.OnNewLine && !(value is SwiftConstant or SwiftText))
            {
                _at++;
                var arguments = Inside(() => Arguments(")"));
                if (MayTakeAClosure()) arguments.AddRange(Closures());
                value = new SwiftCall(SpanFrom(span), value, arguments);
            }
            else if (IsSign("[") && !Now.OnNewLine)
            {
                _at++;
                var keys = Inside(() => Arguments("]"));
                value = new SwiftIndex(SpanFrom(span), value, keys);
            }
            else if (IsSign("{") && value is not (SwiftConstant or SwiftText or SwiftList or SwiftMap or SwiftTuple or SwiftClosure or SwiftRegex or SwiftKeyPath) && MayTakeAClosure())
            {
                value = new SwiftCall(span, value, Closures()) is var call ? call with { Span = SpanFrom(span) } : value;
            }
            else if (IsSign("!") && Now.LeftBound)
            {
                _at++;
                value = new SwiftForced(SpanFrom(span), value);
            }
            else if (IsSign("?") && Now.LeftBound)
            {
                _at++;
                value = new SwiftMaybe(SpanFrom(span), value);
            }
            else if (IsAnySign(Now) && Now.LeftBound && !Now.RightBound && Now.Text is not ("." or "->" or "=" or "?") && !Now.OnNewLine)
            {
                var sign = Take().Text;
                value = new SwiftPostfix(SpanFrom(span), sign, value);
            }
            else if (IsDirective("#if") && GoesOnInTheWays())
            {
                value = AfterInTheWays(value);
            }
            else return value;
        }
    }

    /// <summary>Whether the #if here holds more of the chain before it: .padding() on a line of its own.</summary>
    private bool GoesOnInTheWays()
    {
        var at = _at + 1;
        while (at < _tokens.Count - 1 && !_tokens[at].OnNewLine) at++;
        return IsSign(_tokens[at], ".") && _tokens[at].RightBound;
    }

    private SwiftExpr AfterInTheWays(SwiftExpr value)
    {
        var chosen = Ways(() =>
        {
            var before = value;
            return new List<SwiftExpr> { After(before) };
        }).Read;
        return chosen is [var read] ? read : value;
    }

    /// <summary>Whether a { here is a closure handed to what is before it, by the rules Swift has for what stands before a block.</summary>
    private bool MayTakeAClosure()
    {
        if (!IsSign("{") || StartsAccessors()) return false;
        if (!_stopsAtABrace) return true;

        var past = PastTheBracketAt(_at);
        var next = _tokens[Math.Min(past, _tokens.Count - 1)];
        if (IsSign(next, "{") || IsWord(next, "where") || IsSign(next, ",")) return true;
        if (next.OnNewLine || next.Kind == SwiftTokenKind.End) return false;
        return IsSign(next, "[") || IsSign(next, "(") || IsSign(next, ".") || IsSign(next, ":") || IsWord(next, "is") || IsWord(next, "as") || IsAnySign(next) && (next.LeftBound || next.IsBetween || next.Text == "=");
    }

    /// <summary>The closures after a call: the first has no name, and each that follows it has one.</summary>
    private List<SwiftArgument> Closures()
    {
        var closures = new List<SwiftArgument> { new(null, Closure(), IsAfter: true) };
        while (Now.Kind == SwiftTokenKind.Name && !IsWord("default") && !IsWord("case") && IsSign(Ahead(), ":") && IsSign(Ahead(2), "{"))
        {
            var label = Take().Text;
            _at++;
            closures.Add(new SwiftArgument(label == "_" ? null : label, Closure(), IsAfter: true));
        }

        return closures;
    }

    // ---- Closures ----

    private SwiftExpr Closure()
    {
        var first = Now;
        Need("{");
        return Inside(() =>
        {
            IReadOnlyList<SwiftParameter> parameters = [];
            IReadOnlyList<SwiftCapture> captures = [];
            SwiftType? gives = null;
            var names = false;
            if (SaysWhatItIsGiven())
            {
                while (IsSign("@")) Attribute();
                if (IsSign("[")) captures = Captures();
                if (IsSign("("))
                {
                    _at++;
                    (parameters, names) = (ClosureParameters(), true);
                }
                else if (!IsWord("in") && !IsSign("->") && !IsWord("async") && !IsWord("throws"))
                {
                    var given = new List<SwiftParameter>();
                    do given.Add(Given(Take()));
                    while (TakeSign(","));
                    (parameters, names) = (given, true);
                }

                while (TakeWord("async") || TakeWord("throws") || TakeWord("rethrows"))
                    if (IsSign("(")) _at = PastTheBracketAt(_at);
                if (TakeSign("->")) gives = Type();
                NeedWord("in");
            }

            var start = Now;
            var statements = Statements(() => IsSign("}"));
            var body = new SwiftBlock(statements.Count == 0 ? SpanOf(start) : SpanFrom(start), statements);
            Need("}");
            return new SwiftClosure(SpanFrom(first), parameters, gives, body) { NamesParameters = names, Captures = captures };
        }, isAPattern: false);
    }

    private SwiftParameter Given(SwiftToken name) => new(SpanOf(name), null, name.Text, null, null, false);

    /// <summary>Whether what stands here, up to in, says what the closure is given: a, b in; (a: Int) -> Int in; [weak self] in.</summary>
    private bool SaysWhatItIsGiven()
    {
        var at = _at;
        while (IsSign(_tokens[at], "@"))
        {
            at += 2;
            if (IsSign(_tokens[at], "(") && _tokens[at].LeftBound) at = PastTheBracketAt(at);
        }

        var hasCaptures = IsSign(_tokens[at], "[");
        if (hasCaptures) at = PastTheBracketAt(at);
        if (IsWord(_tokens[at], "in")) return true;
        if (IsSign(_tokens[at], "(")) at = PastTheBracketAt(at);
        else if (IsName(_tokens[at]) && !IsWord(_tokens[at], "async"))
        {
            at++;
            while (IsSign(_tokens[at], ",") && at + 1 < _tokens.Count && _tokens[at + 1].Kind == SwiftTokenKind.Name) at += 2;
        }
        else if (!IsWord(_tokens[at], "async") && !IsWord(_tokens[at], "throws") && !IsSign(_tokens[at], "->")) return false;

        while (IsWord(_tokens[at], "async") || IsWord(_tokens[at], "throws") || IsWord(_tokens[at], "rethrows"))
        {
            at++;
            if (IsSign(_tokens[at], "(")) at = PastTheBracketAt(at);
        }

        if (IsSign(_tokens[at], "->")) at = EndOfAType(at + 1);
        return at >= 0 && IsWord(_tokens[at], "in");
    }

    private List<SwiftCapture> Captures()
    {
        Need("[");
        var captures = new List<SwiftCapture>();
        while (!IsSign("]"))
        {
            var first = Now;
            string? how = null;
            if ((IsWord("weak") || IsWord("unowned")) && (Ahead().Kind == SwiftTokenKind.Name || IsSign(Ahead(), "(")))
            {
                how = Take().Text;
                if (IsSign("(")) _at = PastTheBracketAt(_at);
            }

            if (IsWord("let") || IsWord("var")) _at++;
            var name = Take().Text;
            var value = TakeSign("=") ? Expression() : null;
            captures.Add(new SwiftCapture(SpanFrom(first), how, name, value));
            if (!TakeSign(",")) break;
        }

        Need("]");
        return captures;
    }

    private List<SwiftParameter> ClosureParameters()
    {
        var parameters = new List<SwiftParameter>();
        while (!IsSign(")"))
        {
            var first = Now;
            while (IsSign("@")) Attribute();

            // ((name, age)) in, which takes a pair apart as older Swift let it.
            if (IsSign("("))
            {
                var pattern = NamingPart(changes: false);
                parameters.Add(new SwiftParameter(SpanFrom(first), null, pattern is SwiftNamed named ? named.Name : "_", null, null, false));
                if (!TakeSign(",")) break;
                continue;
            }

            var name = Take();
            if (Now.Kind == SwiftTokenKind.Name) name = Take();
            SwiftType? type = null;
            var many = false;
            if (TakeSign(":"))
            {
                type = Type();
                many = TakeSign("...");
            }

            parameters.Add(new SwiftParameter(SpanFrom(first), null, name.Text, type, null, many));
            if (!TakeSign(",")) break;
        }

        Need(")");
        return parameters;
    }

    // ---- Whether < starts types ----

    /// <summary>
    /// The place after the &gt; that closes the &lt; here, where what stands between them can only be types and what follows can only
    /// come after types, as Swift decides it: max&lt;Int&gt;(a, b), and not a &lt; b. Else -1.
    /// </summary>
    private int EndOfTypes(int at)
    {
        var (open, brackets) = (0, 0);
        for (; at < _tokens.Count - 1; at++)
        {
            var token = _tokens[at];
            if (token.Kind == SwiftTokenKind.Name)
            {
                if (!token.IsQuoted && Kept.Contains(token.Text) && token.Text is not ("Any" or "Self" or "inout" or "throws" or "rethrows")) return -1;

                // Two names side by side are no type, but for the words that go before one.
                if (at > 0 && _tokens[at - 1] is { Kind: SwiftTokenKind.Name, Text: not ("any" or "some" or "each" or "repeat" or "inout" or "async" or "sending" or "of" or "borrowing" or "consuming") } before && !IsWord(token, "async") && !IsWord(token, "throws") && !IsWord(token, "of") && open > 0 && !IsSign(_tokens[at - 1], "<") && before.Kind == SwiftTokenKind.Name) return -1;
                continue;
            }

            if (token.Kind == SwiftTokenKind.Whole) continue;
            if (token.Kind != SwiftTokenKind.Sign) return -1;

            switch (token.Text)
            {
                case "(" or "[": brackets++; continue;
                case ")" or "]": if (--brackets < 0) return -1; continue;
                case "," or "." or ":" or "->" or "&" or "@" or "..." or "~": continue;
            }

            for (var i = 0; i < token.Text.Length; i++)
            {
                var sign = token.Text[i];
                if (sign == '<') open++;
                else if (sign == '>')
                {
                    if (--open > 0) continue;
                    if (brackets != 0) return -1;
                    return MayFollowTypes(at, token.Text[(i + 1)..]) ? at + 1 : -1;
                }
                else if (sign is not ('?' or '!')) return -1;
            }
        }

        return -1;
    }

    private bool MayFollowTypes(int at, string restOfTheSign)
    {
        if (restOfTheSign.Length > 0) return restOfTheSign[0] is '?' or '!' or '.';

        var next = _tokens[at + 1];
        if (next.Kind == SwiftTokenKind.End) return true;
        if (next.Kind != SwiftTokenKind.Sign) return next.OnNewLine;
        if (next.Text is "(" or "[") return !next.OnNewLine;
        return next.Text is ")" or "]" or "{" or "}" or "." or "," or ";" or ":" or "=" or "&" || next.Text is "?" or "!" && next.LeftBound;
    }

    /// <summary>The place after a type that starts here, or -1 where none does: for what stands between -> and in.</summary>
    private int EndOfAType(int at)
    {
        var (before, signs) = (_at, _tokens.GetRange(at, Math.Min(_tokens.Count - at, 200)));
        try
        {
            _at = at;
            Type();
            return _at;
        }
        catch (CannotRead)
        {
            return -1;
        }
        finally
        {
            _at = before;
            for (var i = 0; i < signs.Count; i++) _tokens[at + i] = signs[i];
        }
    }
}
