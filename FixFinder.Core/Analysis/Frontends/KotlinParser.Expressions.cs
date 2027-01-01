using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Frontends;

internal sealed partial class KotlinParser
{
    /// <summary>How tightly each sign holds what stands on either side of it: the higher, the tighter. A name between two values is 6.</summary>
    private static readonly Dictionary<string, int> Strength = new(StringComparer.Ordinal)
    {
        ["||"] = 1, ["&&"] = 2, ["=="] = 3, ["!="] = 3, ["==="] = 3, ["!=="] = 3, ["<"] = 4, [">"] = 4, ["<="] = 4, [">="] = 4,
        ["in"] = 5, ["!in"] = 5, ["is"] = 5, ["!is"] = 5, ["?:"] = 6, [".."] = 8, ["..<"] = 8, ["+"] = 9, ["-"] = 9, ["*"] = 10, ["/"] = 10, ["%"] = 10,
        ["as"] = 11, ["as?"] = 11,
    };

    private const int NameStrength = 7;

    private static readonly HashSet<string> StoringSigns = new(StringComparer.Ordinal) { "=", "+=", "-=", "*=", "/=", "%=" };

    /// <summary>The signs a line can start with and still belong to the line before.</summary>
    private static readonly HashSet<string> CarriesOn = new(StringComparer.Ordinal) { "?:", "&&", "||", "as", "as?" };

    // ---- Blocks and statements ----

    private KotlinBlock Block()
    {
        var first = Now;
        Need("{");
        var statements = Inside(heldOpen: false, StatementsToTheBrace);
        return new KotlinBlock(SpanFrom(first), statements);
    }

    private List<KotlinNode> StatementsToTheBrace()
    {
        var statements = new List<KotlinNode>();
        while (!TakeSign("}"))
        {
            if (TakeSign(";")) continue;
            statements.Add(Statement());
            if (!IsSign("}") && !IsSign(";") && !Now.OnNewLine) throw Unexpected("a new line");
        }

        return statements;
    }

    private KotlinNode Statement() => Nested<KotlinNode>(() =>
    {
        var first = Now;
        var (words, annotations) = WhatStandsBefore();
        if (Declared(first, words, annotations, isLocal: true) is not { } declared) return Expression();
        return declared is KotlinFunction { Name: null } ? AfterAValue(first, new KotlinMade(declared.Span, declared)) : declared;
    });

    /// <summary>What an if or a loop runs: a block, or one expression. { n -> ... } is a lambda even here.</summary>
    private KotlinExpr Branch()
    {
        if (!IsSign("{")) return Expression();

        var start = _at;
        _at++;
        var names = LambdasParameters();
        _at = start;
        return names is null ? Block() : Expression();
    }

    // ---- Expressions ----

    private KotlinExpr Expression() => Nested(() =>
    {
        var first = Now;
        var target = Joined(1);
        if (IsOnANewLine || Now.Kind != KotlinTokenKind.Sign || !StoringSigns.Contains(Now.Text)) return target;

        var sign = Take().Text;
        var value = Expression();
        return new KotlinAssign(SpanFrom(first), target, sign, value);
    });

    /// <summary>Values and the signs between them, down to a strength.</summary>
    private KotlinExpr Joined(int weakest)
    {
        var first = Now;
        var left = BeforeAValue();
        while (SignHere() is var (sign, strength, words) && strength >= weakest)
        {
            _at += words;
            left = sign switch
            {
                "is" or "!is" => new KotlinTypeTest(default!, left, Type(), sign == "!is"),
                "as" or "as?" => new KotlinCast(default!, left, Type(), sign == "as?"),
                _ => new KotlinBinary(default!, sign, left, Joined(strength + 1)),
            };
            left = left with { Span = SpanFrom(first) };
        }

        return left;
    }

    /// <summary>The sign or the word here that stands between two values, how tightly it holds them, and how many tokens it is; 0 for none.</summary>
    private (string Sign, int Strength, int Tokens) SignHere()
    {
        if (Now.Kind is not (KotlinTokenKind.Sign or KotlinTokenKind.Name)) return ("", 0, 0);

        var (sign, count) = IsWord("as") && IsSign(Ahead(), "?") && Ahead().Touches ? ("as?", 2) : (Now.Text, 1);
        var isAName = IsName(Now);
        if (IsOnANewLine && (isAName || !CarriesOn.Contains(sign))) return ("", 0, 0);
        if (isAName) return (sign, NameStrength, 1);
        return Now.IsQuoted || !Strength.TryGetValue(sign, out var strength) ? ("", 0, 0) : (sign, strength, count);
    }

    private KotlinExpr BeforeAValue() => Nested(() =>
    {
        var first = Now;
        if (IsSign("@"))
        {
            SkipAnnotations();
            return BeforeAValue();
        }

        if (IsName(Now) && IsSign(Ahead(), "@") && Ahead().Touches)
        {
            _at += 2;
            var labelled = IsSign("{") && !_isHeldOpen && Ahead(-1).OnNewLine ? Branch() : BeforeAValue();
            return new KotlinLabelled(SpanFrom(first), first.Text, labelled);
        }

        if (Now.Kind == KotlinTokenKind.Sign && Now.Text is "-" or "+" or "!" or "++" or "--" or "!!" && Now.Kind == KotlinTokenKind.Sign)
        {
            var sign = Take().Text;
            var operand = BeforeAValue();
            var span = SpanFrom(first);
            return sign == "!!" ? new KotlinUnary(span, "!", new KotlinUnary(span with { Column = span.Column + 1 }, "!", operand, false), false) : new KotlinUnary(span, sign, operand, false);
        }

        return AfterAValue(first, Value());
    });

    /// <summary>What follows a value and is asked of it: .name, ?.name, [0], (n), { ... }, ++, !!, ::name.</summary>
    private KotlinExpr AfterAValue(KotlinToken first, KotlinExpr value)
    {
        while (true)
        {
            if (IsSign(".") || IsSign("?."))
            {
                var safe = Take().Text == "?.";
                var asked = Now;
                var selector = Asked();
                if (!Now.OnNewLine || _isHeldOpen) selector = Called(asked, selector) ?? selector;
                value = new KotlinDot(SpanFrom(first), value, selector, safe);
                continue;
            }

            if (IsOnANewLine) return value;

            if (IsSign("["))
            {
                _at++;
                var keys = Listed("]", Expression);
                value = new KotlinIndex(SpanFrom(first), value, keys);
            }
            else if (IsSign("::") || IsSign("?") && IsSign(Ahead(), "::"))
            {
                TakeSign("?");
                value = Reference(first, value);
            }
            else if (IsSign("++") || IsSign("--") || IsSign("!!"))
            {
                var sign = Take().Text;
                value = new KotlinUnary(SpanFrom(first), sign, value, true);
            }
            else if (Called(first, value) is { } called)
            {
                value = called;
            }
            else
            {
                return value;
            }
        }
    }

    /// <summary>What is asked of a value after a dot: a name, or what brackets hold.</summary>
    private KotlinExpr Asked()
    {
        if (IsName(Now)) return new KotlinName(SpanOf(Now), Take().Text);
        return IsSign("(") || Now.Kind == KotlinTokenKind.Text || IsWord("this") || IsSign("{") ? Value() : throw Unexpected("a name");
    }

    private KotlinReference Reference(KotlinToken first, KotlinExpr? of)
    {
        Need("::");
        var name = TakeWord("class") ? "class" : NeedName().Text;
        return new KotlinReference(SpanFrom(first), of, name);
    }

    // ---- Calls ----

    /// <summary>The call of a value where one follows it here - (1, 2), &lt;Int&gt;(), { ... } - or null.</summary>
    private KotlinCall? Called(KotlinToken first, KotlinExpr callee)
    {
        IReadOnlyList<KotlinType> types = [];
        var start = _at;
        if (IsSign("<"))
        {
            if (TypesOfACall() is not { } given) return null;
            types = given;
        }

        var takesBrackets = IsSign("(") && (types.Count == 0 || !Now.OnNewLine || _isHeldOpen);
        if (!takesBrackets && types.Count == 0 && !StartsALambdaHandedOver()) return null;

        var arguments = takesBrackets ? Arguments().ToList() : [];
        while (StartsALambdaHandedOver())
        {
            string? label = null;
            SkipAnnotations();
            var from = Now;
            if (IsName(Now) && IsSign(Ahead(), "@"))
            {
                label = Take().Text;
                _at++;
            }

            KotlinExpr lambda = Lambda();
            arguments.Add(new KotlinArgument(null, false, label is null ? lambda : new KotlinLabelled(SpanFrom(from), label, lambda), true));
        }

        return _at == start ? null : new KotlinCall(SpanFrom(first), callee, types, arguments);
    }

    private bool StartsALambdaHandedOver()
    {
        if (!_takesALambda) return false;
        if (IsSign("{")) return true;
        if (IsName(Now) && IsSign(Ahead(), "@") && Ahead().Touches) return !IsOnANewLine && IsSign(Ahead(2), "{");

        // foo @Composable { ... }
        if (!IsSign("@") || IsOnANewLine || Now.Touches) return false;
        var start = _at;
        try
        {
            SkipAnnotations();
            return IsSign("{");
        }
        catch (CannotRead)
        {
            return false;
        }
        finally
        {
            _at = start;
        }
    }

    /// <summary>The types a call is given, or null where the &lt; here compares two values: a &lt; b.</summary>
    private List<KotlinType>? TypesOfACall()
    {
        var after = AfterTheTypes(_at);
        if (after < 0) return null;

        var start = _at;
        try
        {
            var types = TypeArguments();
            if (_at == after) return types;
        }
        catch (CannotRead)
        {
            // What only looked like types is two values compared.
        }

        _at = start;
        return null;
    }

    /// <summary>The place after the &gt; that closes types opened at a place, or -1 where something no type can hold comes first.</summary>
    private int AfterTheTypes(int at)
    {
        for (var open = 0; at < tokens.Count; at++)
        {
            var token = tokens[at];
            if (token.Kind == KotlinTokenKind.Name && (IsName(token) || token.Text is "in")) continue;
            if (token.Kind != KotlinTokenKind.Sign) return -1;
            if (token.Text == "<") open++;
            else if (token.Text == ">" && --open == 0) return at + 1;
            else if (token.Text is not (">" or "." or "," or "?" or "?." or "*" or "(" or ")" or "->" or "&" or ":" or "@")) return -1;
        }

        return -1;
    }

    private IReadOnlyList<KotlinArgument> Arguments()
    {
        Need("(");
        return Listed(")", () =>
        {
            SkipAnnotations();
            var name = IsName(Now) && IsSign(Ahead(), "=") ? Take().Text : null;
            if (name is not null) _at++;
            var isSpread = TakeSign("*");
            return new KotlinArgument(name, isSpread, Expression(), false);
        });
    }

    // ---- Lambdas ----

    private KotlinLambda Lambda()
    {
        var first = Now;
        Need("{");
        return Inside(heldOpen: false, () =>
        {
            var parameters = LambdasParameters();
            var start = Now;
            var statements = StatementsToTheBrace();
            var body = new KotlinBlock(statements.Count == 0 ? SpanOf(start) : statements[0].Span with { EndLine = statements[^1].Span.EndLine, EndColumn = statements[^1].Span.EndColumn }, statements);
            return new KotlinLambda(SpanFrom(first), parameters ?? [], body) { NamesParameters = parameters is not null };
        });
    }

    /// <summary>What a lambda calls the values it is given, up to its ->, or null where it names none.</summary>
    private List<KotlinParameter>? LambdasParameters()
    {
        if (TakeSign("->")) return [];
        if (!IsName(Now) && !IsSign("(") && !IsSign("@")) return null;

        var start = _at;
        try
        {
            var parameters = new List<KotlinParameter>();
            while (!TakeSign("->"))
            {
                SkipAnnotations();
                var first = Now;
                if (TakeSign("("))
                {
                    var names = Listed(")", NameTakenApart);
                    var of = TakeSign(":") ? Type() : null;
                    parameters.Add(new KotlinParameter(SpanFrom(first), "", of, null, null, false, names));
                }
                else
                {
                    var name = NeedName().Text;
                    var type = TakeSign(":") ? Type() : null;
                    parameters.Add(new KotlinParameter(SpanFrom(first), name, type, null, null, false, null));
                }

                if (!TakeSign(",") && !IsSign("->")) break;
            }

            if (IsSign(Before, "->")) return parameters;
        }
        catch (CannotRead)
        {
            // What only looked like names is the first thing the lambda does.
        }

        _at = start;
        return null;
    }

    // ---- One value ----

    private KotlinExpr Value()
    {
        var first = Now;
        switch (first.Kind)
        {
            case KotlinTokenKind.Whole:
                return new KotlinConstant(SpanOf(Take()), LiteralKind.Integer, first.Value, first.Text);

            case KotlinTokenKind.Real:
                return new KotlinConstant(SpanOf(Take()), LiteralKind.Real, first.Value, first.Text);

            case KotlinTokenKind.Character:
                return new KotlinConstant(SpanOf(Take()), LiteralKind.Character, first.Value, first.Text);

            case KotlinTokenKind.Text:
                _at++;
                return new KotlinText(SpanOf(first), [.. first.Pieces.Select(piece => new KotlinTextPart(piece.Text, piece.Put is { } put ? PutInto(put) : null))]);

            case KotlinTokenKind.Sign when first.Text == "(":
                _at++;
                var inside = Inside(heldOpen: true, Expression);
                Need(")");
                return inside;

            case KotlinTokenKind.Sign when first.Text == "[":
                _at++;
                var items = Listed("]", Expression);
                return new KotlinItems(SpanFrom(first), items);

            case KotlinTokenKind.Sign when first.Text == "{":
                return Lambda();

            case KotlinTokenKind.Sign when first.Text == "::":
                return Reference(first, null);

            case KotlinTokenKind.Name when IsName(first):
                _at++;
                return new KotlinName(SpanOf(first), first.Text);

            case KotlinTokenKind.Name:
                return Worded(first);

            default:
                throw Unexpected("a value");
        }
    }

    /// <summary>What ${...} puts into a text, whose tokens are its own.</summary>
    private KotlinExpr PutInto(IReadOnlyList<KotlinToken> put)
    {
        var last = put.Count > 0 ? put[^1] : Before;
        var inside = new KotlinParser(file, [.. put, last with { Kind = KotlinTokenKind.End, Text = "", OnNewLine = true }], _depth, _mayBeAnything);
        var statements = new List<KotlinNode>();
        while (inside.Now.Kind != KotlinTokenKind.End)
        {
            if (!inside.TakeSign(";")) statements.Add(inside.Statement());
        }

        return statements is [KotlinExpr only] ? only : new KotlinBlock(SpanOf(last), statements);
    }

    /// <summary>A value that starts with one of Kotlin's own words.</summary>
    private KotlinExpr Worded(KotlinToken first)
    {
        switch (first.Text)
        {
            case "true" or "false":
                return new KotlinConstant(SpanOf(Take()), LiteralKind.Boolean, first.Text == "true", first.Text);

            case "null":
                return new KotlinConstant(SpanOf(Take()), LiteralKind.Null, null, first.Text);

            case "this":
                _at++;
                var whose = Label();
                return new KotlinThis(SpanFrom(first), whose);

            case "super":
                _at++;
                KotlinType? of = null;
                if (TakeSign("<"))
                {
                    of = Type();
                    Need(">");
                }

                var label = Label();
                return new KotlinSuper(SpanFrom(first), of, label);

            case "if":
                return If(first);

            case "when":
                return When(first);

            case "try":
                return Try(first);

            case "for":
                return For(first);

            case "while":
                _at++;
                var asked = Bracketed();
                return new KotlinWhile(default!, asked, LoopsBody(), false) is var whilst ? whilst with { Span = SpanFrom(first) } : whilst;

            case "do":
                _at++;
                var body = IsWord("while") ? null : LoopsBody();
                TakeSign(";");
                NeedWord("while");
                var askedAfter = Bracketed();
                return new KotlinWhile(SpanFrom(first), askedAfter, body, true);

            case "return":
                _at++;
                var from = Label();
                var given = EndsHere() ? null : Expression();
                return new KotlinReturn(SpanFrom(first), from, given);

            case "throw":
                _at++;
                var thrown = Expression();
                return new KotlinThrow(SpanFrom(first), thrown);

            case "break" or "continue":
                _at++;
                var left = Label();
                return new KotlinLeave(SpanFrom(first), first.Text == "continue", left);

            case "object":
                var made = Nested(() => Object(first, []));
                return new KotlinMade(made.Span, made);

            case "fun":
                var function = Nested(() => Function(first));
                return new KotlinMade(function.Span, function);

            default:
                throw Unexpected("a value");
        }
    }

    /// <summary>The label written right after a word: @loop of break@loop.</summary>
    private string? Label()
    {
        if (!IsSign("@") || !Now.Touches || !IsName(Ahead()) || !Ahead().Touches) return null;
        _at++;
        return Take().Text;
    }

    /// <summary>Whether nothing is left here for a return to give: the line, the brackets or the block ends.</summary>
    private bool EndsHere() =>
        IsOnANewLine || Now.Kind == KotlinTokenKind.End || Now.Kind == KotlinTokenKind.Sign && Now.Text is "}" or ")" or "]" or ";" or "," or "->" or "?:" && Now.Kind == KotlinTokenKind.Sign || IsWord("else");

    private KotlinExpr Bracketed()
    {
        Need("(");
        var asked = Inside(heldOpen: true, Expression);
        Need(")");
        return asked;
    }

    private KotlinIf If(KotlinToken first)
    {
        _at++;
        var condition = Bracketed();
        var then = IsSign(";") || IsWord("else") ? null : Branch();
        if (IsSign(";") && IsWord(Ahead(), "else") && !IsSign(Ahead(2), "->")) _at++;

        // The else of a when stands after an if with none of its own: else -> is not this one's.
        KotlinExpr? otherwise = null;
        if (IsWord("else") && !IsSign(Ahead(), "->"))
        {
            _at++;
            otherwise = IsSign(";") ? null : Branch();
        }

        return new KotlinIf(SpanFrom(first), condition, then, otherwise);
    }

    private KotlinExpr? LoopsBody() => IsSign(";") ? null : Branch();

    private KotlinFor For(KotlinToken first)
    {
        _at++;
        Need("(");
        var (names, takesApart, items) = Inside(heldOpen: true, () =>
        {
            SkipAnnotations();
            if (!TakeWord("val")) TakeWord("var");
            var each = Now;
            var isApart = TakeSign("(");
            List<KotlinParameter> called;
            if (isApart)
            {
                called = Listed(")", NameTakenApart).Select(name => new KotlinParameter(SpanOf(each), name, null, null, null, false, null)).ToList();
            }
            else
            {
                var name = NeedName().Text;
                var type = TakeSign(":") ? Type() : null;
                called = [new KotlinParameter(SpanFrom(each), name, type, null, null, false, null)];
            }

            NeedWord("in");
            return (called, isApart, Expression());
        });
        Need(")");
        var body = LoopsBody();
        return new KotlinFor(SpanFrom(first), names, takesApart, items, body);
    }

    private KotlinTry Try(KotlinToken first)
    {
        _at++;
        var body = Block();
        var catches = new List<KotlinCatch>();
        while (IsWord("catch") && IsSign(Ahead(), "("))
        {
            var caught = Take();
            _at++;
            var (name, type) = Inside(heldOpen: true, () =>
            {
                SkipAnnotations();
                var called = NeedName().Text;
                Need(":");
                return (called, Type());
            });
            TakeSign(",");
            Need(")");
            var does = Block();
            catches.Add(new KotlinCatch(SpanFrom(caught), name, type, does));
        }

        if (catches.Count == 0) NeedWord("finally");
        var last = catches.Count == 0 || IsWord("finally") && IsSign(Ahead(), "{") && TakeWord("finally") ? Block() : null;
        return new KotlinTry(SpanFrom(first), body, catches, last);
    }

    private KotlinWhen When(KotlinToken first)
    {
        _at++;
        KotlinNode? subject = null;
        if (TakeSign("("))
        {
            subject = Inside<KotlinNode>(heldOpen: true, () =>
            {
                SkipAnnotations();
                return IsWord("val") || IsWord("var") ? Property(Now, isLocal: true) : Expression();
            });
            Need(")");
        }

        Need("{");
        var branches = Inside(heldOpen: false, () =>
        {
            var read = new List<KotlinBranch>();
            while (!TakeSign("}"))
            {
                if (!TakeSign(";")) read.Add(WhensBranch());
            }

            return read;
        });
        return new KotlinWhen(SpanFrom(first), subject, branches);
    }

    private KotlinBranch WhensBranch()
    {
        var first = Now;
        var conditions = new List<KotlinCondition>();
        if (!TakeWord("else"))
        {
            do
            {
                if (IsSign("->")) break;
                conditions.Add(WhensCondition());
            }
            while (TakeSign(","));
        }

        var guard = TakeWord("if") ? Expression() : null;
        Need("->");
        var body = Branch();
        return new KotlinBranch(SpanFrom(first), conditions, guard, body);
    }

    private KotlinCondition WhensCondition()
    {
        var first = Now;
        if (IsWord("in") || IsSign("!in"))
        {
            var sign = Take().Text;
            var range = Expression();
            return new KotlinCondition(SpanFrom(first), sign, range, null);
        }

        if (IsWord("is") || IsSign("!is"))
        {
            var sign = Take().Text;
            var type = Type();
            return new KotlinCondition(SpanFrom(first), sign, null, type);
        }

        var value = Expression();
        return new KotlinCondition(SpanFrom(first), null, value, null);
    }
}
