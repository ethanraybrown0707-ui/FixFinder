using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Frontends;

internal sealed partial class RustParser
{
    private static readonly Dictionary<string, int> BinaryStrength = new(StringComparer.Ordinal)
    {
        ["||"] = 1, ["&&"] = 2,
        ["=="] = 3, ["!="] = 3, ["<"] = 3, [">"] = 3, ["<="] = 3, [">="] = 3,
        ["|"] = 4, ["^"] = 5, ["&"] = 6, ["<<"] = 7, [">>"] = 7,
        ["+"] = 8, ["-"] = 8, ["*"] = 9, ["/"] = 9, ["%"] = 9,
    };

    private const int AndStrength = 2;
    private const int ComparisonStrength = 3;

    private static readonly HashSet<string> StoringSigns = new(StringComparer.Ordinal) { "+=", "-=", "*=", "/=", "%=", "^=", "&=", "|=", "<<=", ">>=" };

    /// <summary>The standard library's macros whose arguments are expressions with commas between them.</summary>
    private static readonly HashSet<string> MacrosOfExpressions = new(StringComparer.Ordinal)
    {
        "println", "print", "eprintln", "eprint", "format", "format_args", "write", "writeln", "panic", "assert", "assert_eq", "assert_ne",
        "debug_assert", "debug_assert_eq", "debug_assert_ne", "todo", "unimplemented", "unreachable", "vec", "dbg", "concat", "stringify", "env",
        "option_env", "include_str", "include_bytes", "line", "file", "column", "module_path", "compile_error",
    };

    /// <summary>Whether <c>Name { ... }</c> makes a struct here: not in a condition or a match's subject, where the brace starts the block.</summary>
    private bool _madeAllowed = true;

    private T With<T>(bool madeAllowed, Func<T> read)
    {
        var before = _madeAllowed;
        _madeAllowed = madeAllowed;
        try
        {
            return read();
        }
        finally
        {
            _madeAllowed = before;
        }
    }

    // ---- Blocks and statements ----

    private RustBlock Block(string? label = null) => With(true, () => Nested(() => ReadBlock(label)));

    private RustBlock ReadBlock(string? label)
    {
        var first = Now;
        Need("{");
        SkipInnerAttributes();
        var statements = new List<RustStatement>();
        RustExpr? value = null;

        while (!IsSign("}"))
        {
            if (TakeSign(";")) continue;
            var start = Now;
            var attributes = Attributes();

            if (IsWord("let"))
            {
                var let = LetStatement(start);
                statements.Add(let.Value is { } given && DependsOnTheBuild(attributes) ? let with { Value = new RustOnlySometimes(given.Span, given) } : let);
                continue;
            }

            if (StartsItem())
            {
                statements.AddRange(Item().Select(item => new RustItemStatement(item.Span, item with { Attributes = attributes })));
                continue;
            }

            var expression = StatementExpression();
            var read = DependsOnTheBuild(attributes) ? new RustOnlySometimes(expression.Span, expression) : expression;
            if (TakeSign(";"))
            {
                statements.Add(new RustDo(SpanFrom(start), read));
            }
            else if (IsSign("}"))
            {
                value = read;
            }
            else if (EndsItself(expression))
            {
                statements.Add(new RustDo(SpanFrom(start), read));
            }
            else
            {
                throw Unexpected("';'");
            }
        }

        Need("}");
        return new RustBlock(SpanFrom(first), statements, value, label);
    }

    private static bool DependsOnTheBuild(IReadOnlyList<string> attributes) => attributes.Any(attribute => attribute.StartsWith("cfg", StringComparison.Ordinal));

    private RustLet LetStatement(RustToken first)
    {
        NeedWord("let");
        var pattern = Pattern();
        var type = TakeSign(":") ? Type() : null;
        var value = TakeSign("=") ? Expression() : null;
        var otherwise = TakeWord("else") ? Block() : null;
        Need(";");
        return new RustLet(SpanFrom(first), pattern, type, value, otherwise);
    }

    /// <summary>Whether an expression written as a statement needs no semicolon: one that ends in a brace of its own.</summary>
    private bool EndsItself(RustExpr expression) =>
        expression is RustBlock or RustIf or RustMatch or RustLoop or RustWhile or RustFor || expression is RustMacro && IsSign(Before, "}");

    /// <summary>
    /// An expression where a statement starts. One that ends in a block is the whole statement - <c>if a { b } *c = 1;</c> is two -
    /// unless a dot or a ? goes on from it.
    /// </summary>
    private RustExpr StatementExpression()
    {
        if (!StartsBlockLike()) return Expression();

        var first = Now;
        var blockLike = Nested(PrimaryExpression);
        if (!IsSign(".") && !IsSign("?")) return blockLike;
        return AssignmentAfter(first, RangeAfter(first, BinaryAfter(first, CastAfter(first, PostfixAfter(first, blockLike)), 0)));
    }

    private bool StartsBlockLike()
    {
        if (IsSign("{")) return true;
        if (Now.Kind == RustTokenKind.Lifetime) return IsSign(Ahead(), ":");
        if (Now.Kind != RustTokenKind.Name) return false;

        return Now.Text switch
        {
            "if" or "match" or "while" or "loop" or "for" => true,
            "unsafe" => IsSign(Ahead(), "{"),
            _ => false,
        };
    }

    // ---- Expressions ----

    private RustExpr Expression() => Nested(() =>
    {
        var first = Now;
        Attributes();
        return AssignmentAfter(first, RangeExpression());
    });

    private RustExpr AssignmentAfter(RustToken first, RustExpr target)
    {
        var stores = Now.Kind == RustTokenKind.Sign && (Now.Text == "=" || StoringSigns.Contains(Now.Text));
        if (!stores) return target;

        var sign = Take().Text;
        var value = Expression();
        return new RustAssign(SpanFrom(first), target, sign == "=" ? null : sign[..^1], value);
    }

    private RustExpr RangeExpression()
    {
        var first = Now;
        if (IsSign("..") || IsSign("..="))
        {
            var holdsItsEnd = Take().Text == "..=";
            var high = StartsExpression() ? BinaryExpression(0) : null;
            return new RustRange(SpanFrom(first), null, high, holdsItsEnd);
        }

        return RangeAfter(first, BinaryExpression(0));
    }

    private RustExpr RangeAfter(RustToken first, RustExpr low)
    {
        if (!IsSign("..") && !IsSign("..=")) return low;
        var holdsItsEnd = Take().Text == "..=";
        var high = StartsExpression() ? BinaryExpression(0) : null;
        return new RustRange(SpanFrom(first), low, high, holdsItsEnd);
    }

    /// <summary>Whether an expression can start here, for the forms whose value may be left out: return, break and a range.</summary>
    private bool StartsExpression() => Now.Kind switch
    {
        RustTokenKind.End => false,
        RustTokenKind.Sign => Now.Text switch
        {
            "{" => _madeAllowed,
            "(" or "[" or "-" or "!" or "*" or "&" or "&&" or "|" or "||" or "::" or "<" or "<<" or ".." or "..=" => true,
            _ => false,
        },
        RustTokenKind.Name => Now.Text is not ("else" or "as"),
        _ => true,
    };

    private RustExpr BinaryExpression(int above)
    {
        var first = Now;
        return BinaryAfter(first, CastExpression(), above);
    }

    private RustExpr BinaryAfter(RustToken first, RustExpr left, int above)
    {
        while (Now.Kind == RustTokenKind.Sign && BinaryStrength.TryGetValue(Now.Text, out var strength) && strength > above)
        {
            var sign = Take().Text;
            var right = IsWord("let") && strength == AndStrength ? LetCondition() : BinaryExpression(strength);
            left = new RustBinary(SpanFrom(first), sign, left, right);

            // a < b < c is not Rust, so a second comparison is a mistake the compiler reports.
            if (strength == ComparisonStrength && Now.Kind == RustTokenKind.Sign && BinaryStrength.GetValueOrDefault(Now.Text) == ComparisonStrength)
                throw Unexpected("an end to the comparison");
        }

        return left;
    }

    private RustExpr CastExpression()
    {
        var first = Now;
        return CastAfter(first, UnaryExpression());
    }

    private RustExpr CastAfter(RustToken first, RustExpr value)
    {
        while (TakeWord("as"))
        {
            var type = Type();
            value = new RustCast(SpanFrom(first), value, type);
        }

        return value;
    }

    private RustExpr UnaryExpression()
    {
        var first = Now;
        RustSign? sign = null;

        if (TakeSign("-")) sign = RustSign.Negate;
        else if (TakeSign("!")) sign = RustSign.Not;
        else if (TakeSign("*")) sign = RustSign.Follow;
        else if (IsSign("&") || IsSign("&&"))
        {
            TakeFirstOf("&");
            if (IsWord("raw") && Ahead().Kind == RustTokenKind.Name && Ahead().Text is "const" or "mut")
            {
                _at++;
                sign = Take().Text == "mut" ? RustSign.BorrowToChange : RustSign.Borrow;
            }
            else
            {
                sign = TakeWord("mut") ? RustSign.BorrowToChange : RustSign.Borrow;
            }
        }

        if (sign is not { } known) return PostfixAfter(first, Nested(PrimaryExpression));

        var operand = Nested(UnaryExpression);
        return new RustUnary(SpanFrom(first), known, operand);
    }

    private RustExpr PostfixAfter(RustToken first, RustExpr value)
    {
        while (true)
        {
            if (TakeSign("?"))
            {
                value = new RustTry(SpanFrom(first), value);
            }
            else if (IsSign("("))
            {
                _at++;
                var arguments = With(true, () => Listed(")", Expression));
                value = new RustCall(SpanFrom(first), value, arguments);
            }
            else if (IsSign("["))
            {
                _at++;
                var key = With(true, Expression);
                Need("]");
                value = new RustIndex(SpanFrom(first), value, key);
            }
            else if (TakeSign("."))
            {
                if (Now.Kind == RustTokenKind.Whole)
                {
                    var place = Take().Text;
                    value = new RustField(SpanFrom(first), value, place);
                    continue;
                }

                var name = Now;
                NeedName();
                if (name.Text == "await")
                {
                    value = new RustMethodCall(SpanFrom(first), value, "await", SpanFrom(name), [], []);
                    continue;
                }

                IReadOnlyList<RustType> types = [];
                if (IsSign("::"))
                {
                    _at++;
                    types = TypeArguments();
                }

                if (!TakeSign("("))
                {
                    value = new RustField(SpanFrom(first), value, name.Text);
                    continue;
                }

                var nameSpan = new SourceSpan(file, name.Line, name.Column, name.EndLine, name.EndColumn);
                var given = With(true, () => Listed(")", Expression));
                value = new RustMethodCall(SpanFrom(first), value, name.Text, nameSpan, types, given);
            }
            else
            {
                return value;
            }
        }
    }

    private RustExpr LiteralExpression()
    {
        var token = Now;
        var span = new SourceSpan(file, token.Line, token.Column, token.EndLine, token.EndColumn);
        if (token.Kind == RustTokenKind.Name && token.Text is "true" or "false")
        {
            _at++;
            return new RustLiteral(span, LiteralKind.Boolean, token.Text == "true");
        }

        LiteralKind? kind = token.Kind switch
        {
            RustTokenKind.Whole or RustTokenKind.Byte => LiteralKind.Integer,
            RustTokenKind.Real => LiteralKind.Real,
            RustTokenKind.Text or RustTokenKind.ByteText => LiteralKind.Text,
            RustTokenKind.Character => LiteralKind.Character,
            _ => null,
        };

        if (kind is not { } known) throw Unexpected("a value");
        _at++;
        return new RustLiteral(span, known, token.Value, token.Suffix, token.Kind is RustTokenKind.Byte or RustTokenKind.ByteText);
    }

    private RustExpr PrimaryExpression()
    {
        var first = Now;

        switch (Now.Kind)
        {
            case RustTokenKind.Lifetime:
                var label = Take().Text;
                Need(":");
                return Labelled(first, label);

            case RustTokenKind.Sign:
                switch (Now.Text)
                {
                    case "{": return Block();
                    case "(": return Bracketed(first);
                    case "[": return ListExpression(first);
                    case "|" or "||": return Closure(first, false);
                    case "::" or "<" or "<<": return AfterPath(first, (RustPath)PathExpression());
                }

                throw Unexpected("an expression");

            case RustTokenKind.Name:
                break;

            default:
                return LiteralExpression();
        }

        switch (Now.Text)
        {
            case "true" or "false":
                return LiteralExpression();

            case "if":
                return IfExpression();

            case "match":
                return MatchExpression();

            case "loop" or "while" or "for":
                return Labelled(first, null);

            case "unsafe" when IsSign(Ahead(), "{"):
            case "const" when IsSign(Ahead(), "{"):
                _at++;
                return Block();

            case "async" when IsSign(Ahead(), "{") || IsWord(Ahead(), "move") && IsSign(Ahead(2), "{"):
                _at++;
                TakeWord("move");

                // What an async block works out is worked out later, by whatever waits for it.
                var later = Block();
                return new RustClosure(SpanFrom(first), [], later, true);

            case "async" or "move" or "static" when Ahead() is { Kind: RustTokenKind.Sign, Text: "|" or "||" } or { Kind: RustTokenKind.Name, Text: "move" }:
                TakeWord("static");
                TakeWord("async");
                return Closure(first, TakeWord("move"));

            case "return":
                _at++;
                var returned = StartsExpression() ? Expression() : null;
                return new RustReturn(SpanFrom(first), returned);

            case "break":
                _at++;
                var broken = Now.Kind == RustTokenKind.Lifetime && !IsSign(Ahead(), ":") ? Take().Text : null;
                var given = StartsExpression() ? Expression() : null;
                return new RustBreak(SpanFrom(first), broken, given);

            case "continue":
                _at++;
                var continued = Now.Kind == RustTokenKind.Lifetime ? Take().Text : null;
                return new RustContinue(SpanFrom(first), continued);

            case "let":
                return LetCondition();
        }

        return AfterPath(first, (RustPath)PathExpression());
    }

    private RustExpr LetCondition()
    {
        var first = Now;
        NeedWord("let");
        var pattern = Pattern();
        Need("=");

        // The value ends before && and ||, which join it to the next condition.
        var value = With(false, () => BinaryExpression(AndStrength));
        return new RustLetCondition(SpanFrom(first), pattern, value);
    }

    private RustExpr Labelled(RustToken first, string? label)
    {
        if (IsSign("{")) return Block(label);

        if (TakeWord("loop"))
        {
            var body = Block();
            return new RustLoop(SpanFrom(first), body, label);
        }

        if (TakeWord("while"))
        {
            var condition = With(false, Expression);
            var body = Block();
            return new RustWhile(SpanFrom(first), condition, body, label);
        }

        NeedWord("for");
        var pattern = Pattern();
        NeedWord("in");
        var items = With(false, Expression);
        var each = Block();
        return new RustFor(SpanFrom(first), pattern, items, each, label);
    }

    private RustExpr IfExpression()
    {
        var first = Now;
        NeedWord("if");
        var condition = With(false, Expression);
        var then = Block();
        RustExpr? otherwise = null;
        if (TakeWord("else")) otherwise = IsWord("if") ? Nested(IfExpression) : Block();
        return new RustIf(SpanFrom(first), condition, then, otherwise);
    }

    private RustExpr MatchExpression()
    {
        var first = Now;
        NeedWord("match");
        var subject = With(false, Expression);
        Need("{");
        SkipInnerAttributes();
        var arms = new List<RustArm>();
        With(true, () =>
        {
            while (!IsSign("}"))
            {
                Attributes();
                var start = Now;
                var pattern = Pattern();
                var guard = TakeWord("if") ? Expression() : null;
                Need("=>");
                var body = StatementExpression();
                arms.Add(new RustArm(SpanFrom(start), pattern, guard, body));
                if (!TakeSign(",") && !IsSign("}") && !EndsItself(body)) throw Unexpected("','");
            }

            return true;
        });

        Need("}");
        return new RustMatch(SpanFrom(first), subject, arms);
    }

    private RustExpr Bracketed(RustToken first)
    {
        Need("(");
        return With(true, () =>
        {
            var items = new List<RustExpr>();
            var comma = false;
            while (!IsSign(")"))
            {
                items.Add(Expression());
                comma = TakeSign(",");
                if (!comma) break;
            }

            Need(")");
            return items.Count == 1 && !comma ? items[0] : new RustTuple(SpanFrom(first), items);
        });
    }

    private RustExpr ListExpression(RustToken first)
    {
        Need("[");
        return With(true, () => ListItems(first, "]"));
    }

    /// <summary>What is between the brackets of <c>[1, 2]</c>, <c>[0; 5]</c> and vec!'s, up to the one that closes them.</summary>
    private RustExpr ListItems(RustToken first, string closing)
    {
        if (TakeSign(closing)) return new RustList(SpanFrom(first), []);

        var item = Expression();
        if (TakeSign(";"))
        {
            var count = Expression();
            Need(closing);
            return new RustRepeated(SpanFrom(first), item, count);
        }

        if (!TakeSign(","))
        {
            Need(closing);
            return new RustList(SpanFrom(first), [item]);
        }

        var rest = Listed(closing, Expression);
        return new RustList(SpanFrom(first), [item, .. rest]);
    }

    private RustExpr Closure(RustToken first, bool takesWhatItUses)
    {
        var parameters = new List<(RustPattern, RustType?)>();
        if (!TakeSign("||"))
        {
            Need("|");
            while (!IsSign("|"))
            {
                Attributes();
                var pattern = PatternNoEither();
                parameters.Add((pattern, TakeSign(":") ? Type() : null));
                if (!TakeSign(",")) break;
            }

            Need("|");
        }

        // With what it gives back written, a closure's body has to be a block.
        var body = TakeSign("->") && Type() is not null ? Block() : Expression();
        return new RustClosure(SpanFrom(first), parameters, body, takesWhatItUses);
    }

    private RustExpr PathExpression()
    {
        var first = Now;
        TakeSign("::");
        var words = new List<string>();
        IReadOnlyList<RustType> types = [];
        IReadOnlyList<RustType> ownerTypes = [];

        if (TakeFirstOf("<"))
        {
            // <Vec<i32>>::new, and <T as Default>::default.
            var type = Type();
            words.Add(TakeWord("as") ? Type().Name : type.Name);
            types = type.Arguments;
            NeedFirstOf(">");
            Need("::");
        }

        while (true)
        {
            words.Add(NeedName());
            ownerTypes = types;
            types = [];
            if (!TakeSign("::")) break;
            if (!IsSign("<") && !IsSign("<<")) continue;

            types = TypeArguments();
            if (!TakeSign("::")) break;
        }

        return new RustPath(SpanFrom(first), words) { Types = types, OwnerTypes = ownerTypes };
    }

    private RustExpr AfterPath(RustToken first, RustPath path)
    {
        if (IsSign("!") && Ahead() is { Kind: RustTokenKind.Sign, Text: "(" or "[" or "{" })
        {
            _at++;
            return Macro(first, path.Last);
        }

        if (!_madeAllowed || !IsSign("{") || !StartsFields()) return path;

        _at++;
        var fields = new List<(string, RustExpr)>();
        RustExpr? rest = null;
        while (!IsSign("}"))
        {
            Attributes();
            if (TakeSign(".."))
            {
                if (!IsSign("}")) rest = Expression();
                break;
            }

            var name = Now;
            if (Now.Kind is not (RustTokenKind.Name or RustTokenKind.Whole)) throw Unexpected("a field's name");
            _at++;
            var value = TakeSign(":") ? Expression() : new RustPath(SpanFrom(name), [name.Text]);
            fields.Add((name.Text, value));
            if (!TakeSign(",")) break;
        }

        Need("}");
        return new RustMade(SpanFrom(first), path.Words, fields, rest);
    }

    /// <summary>Whether the brace here starts a struct's fields - <c>{ x: 1</c>, <c>{ x, y }</c>, <c>{ ..other</c>, <c>{}</c> - and not a block.</summary>
    private bool StartsFields() =>
        IsSign(Ahead(), "}") || IsSign(Ahead(), "..") || IsSign(Ahead(), "#") ||
        Ahead().Kind is RustTokenKind.Name or RustTokenKind.Whole && Ahead(2) is { Kind: RustTokenKind.Sign, Text: ":" or "," or "}" };

    private RustExpr Macro(RustToken first, string name)
    {
        var from = _at;
        SkipBracketed();
        var after = _at;
        var closing = Before.Text;

        if (name == "matches" || MacrosOfExpressions.Contains(name))
        {
            _at = from + 1;
            return With(true, () => name == "matches" ? Matches(first, closing) : MacroOfExpressions(first, name, closing));
        }

        _at = after;
        var names = _tokens.Skip(from).Take(after - from)
            .SelectMany(token => (token.Kind == RustTokenKind.Name ? [token.Text] : token.Kind == RustTokenKind.Text ? RustWalk.NamesInText(token.Text) : (IEnumerable<string>)[])
                .Select(word => new RustPath(new SourceSpan(file, token.Line, token.Column, token.EndLine, token.EndColumn), [word])))
            .DistinctBy(path => path.Last).ToList();
        return new RustMacro(SpanFrom(first), name, null, names);
    }

    private RustExpr Matches(RustToken first, string closing)
    {
        var subject = Expression();
        Need(",");
        var pattern = Pattern();
        var guard = TakeWord("if") ? Expression() : null;
        TakeSign(",");
        Need(closing);
        return new RustMacro(SpanFrom(first), "matches", [subject], []) { Pattern = pattern, Guard = guard };
    }

    private RustMacro MacroOfExpressions(RustToken first, string name, string closing)
    {
        var arguments = name == "vec"
            ? [ListItems(first, closing)]
            : Listed(closing, () =>
            {
                // width = 5, a name the text's own places use.
                if (Now.Kind == RustTokenKind.Name && IsSign(Ahead(), "=")) _at += 2;
                return Expression();
            });

        return new RustMacro(SpanFrom(first), name, arguments, []);
    }
}
