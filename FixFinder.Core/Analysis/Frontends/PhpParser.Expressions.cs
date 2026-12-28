using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Frontends;

internal sealed partial class PhpParser
{
    /// <summary>How tightly each sign holds what is on both its sides, from PHP's own table, and whether several in a row group from the right.</summary>
    private static readonly Dictionary<string, (int Holds, bool FromTheRight)> Holding = new(StringComparer.OrdinalIgnoreCase)
    {
        ["or"] = (1, false), ["xor"] = (2, false), ["and"] = (3, false),
        ["?"] = (5, false), ["??"] = (6, true), ["||"] = (7, false), ["&&"] = (8, false),
        ["|"] = (9, false), ["^"] = (10, false), ["&"] = (11, false),
        ["=="] = (12, false), ["!="] = (12, false), ["<>"] = (12, false), ["==="] = (12, false), ["!=="] = (12, false), ["<=>"] = (12, false),
        ["<"] = (13, false), ["<="] = (13, false), [">"] = (13, false), [">="] = (13, false),
        ["|>"] = (14, false), ["."] = (15, false), ["<<"] = (16, false), [">>"] = (16, false),
        ["+"] = (17, false), ["-"] = (17, false), ["*"] = (18, false), ["/"] = (18, false), ["%"] = (18, false),
        ["instanceof"] = (20, false), ["**"] = (22, true),
    };

    private const int Loosest = 0;
    private const int OfAWord = 3;
    private const int OfAnAssignment = 4;
    private const int OfNot = 19;
    private const int OfASign = 21;
    private const int OfAPower = 22;

    private static readonly HashSet<string> Assignments = new(StringComparer.Ordinal) { "=", "+=", "-=", "*=", "/=", ".=", "%=", "**=", "&=", "|=", "^=", "<<=", ">>=", "??=" };

    private PhpExpr Expression(int holds = Loosest)
    {
        if (!Reading()) return Missing();
        if (_depth++ > MostNested)
        {
            Problem ??= $"line {Current.Line}: this code is nested too deeply for Axiom to read";
            _depth--;
            return Missing();
        }

        var start = Current;
        var left = Prefixed();

        while (Problem is null && Sign(Current) is { } sign && Holding.TryGetValue(sign, out var how) && how.Holds > holds)
        {
            Take();
            left = sign.ToLowerInvariant() switch
            {
                "?" => Chosen(start, left),
                "instanceof" => Tested(start, left),
                var other => Joined(start, other, left, Expression(how.FromTheRight ? how.Holds - 1 : how.Holds)),
            };
        }

        _depth--;
        return left;
    }

    private PhpBinary Joined(PhpToken start, string sign, PhpExpr left, PhpExpr right) => new(From(start), sign == "<>" ? "!=" : sign, left, right);

    /// <summary>A sign two values can be joined with: punctuation, or one of PHP's words for it.</summary>
    private static string? Sign(PhpToken token) => token.Kind switch
    {
        PhpTokenKind.Sign => token.Text,
        PhpTokenKind.Name when token.Text.ToLowerInvariant() is "and" or "or" or "xor" or "instanceof" => token.Text,
        _ => null,
    };

    private PhpConditional Chosen(PhpToken start, PhpExpr test)
    {
        PhpExpr? whenTrue = null;
        if (!Eat(":"))
        {
            whenTrue = Expression();
            Expect(":");
        }

        var whenFalse = Expression(Holding["?"].Holds);
        return new PhpConditional(From(start), test, whenTrue, whenFalse);
    }

    private PhpInstanceOf Tested(PhpToken start, PhpExpr value)
    {
        var type = Followed(callsToo: false);
        return new PhpInstanceOf(From(start), value, type);
    }

    // ---- What stands before a value ----

    private PhpExpr Prefixed()
    {
        var start = Current;

        if (start.Kind == PhpTokenKind.Cast)
        {
            Take();
            var value = Expression(OfASign);
            return new PhpCast(From(start), start.Text, value);
        }

        if (start.Kind == PhpTokenKind.Sign)
        {
            switch (start.Text)
            {
                case "!":
                    Take();
                    var denied = Expression(OfNot);
                    return new PhpUnary(From(start), "!", denied);
                case "-" or "+" or "~" or "@":
                    Take();
                    var signed = Expression(OfASign);
                    return new PhpUnary(From(start), start.Text, signed);
                case "++" or "--":
                    Take();
                    var stepped = Followed(callsToo: true);
                    return new PhpStep(From(start), stepped, start.Text == "++", GivesOldValue: false);
            }
        }

        return Assigned(start, Followed(callsToo: true));
    }

    /// <summary>A variable with <c>=</c> after it is given a value wherever it stands: <c>!$file = fopen(...)</c> denies what is stored.</summary>
    private PhpExpr Assigned(PhpToken start, PhpExpr target)
    {
        if (Current.Kind != PhpTokenKind.Sign || !CanBeGivenAValue(target)) return target;

        if (Is("++") || Is("--"))
        {
            var up = Take().Text == "++";
            return new PhpStep(From(start), target, up, GivesOldValue: true);
        }

        if (!Assignments.Contains(Current.Text)) return target;
        var sign = Take().Text;
        var byReference = sign == "=" && Is("&");
        if (byReference) Take();
        var value = Expression(OfAnAssignment);
        return new PhpAssign(From(start), target, sign == "=" ? null : sign[..^1], value, byReference);
    }

    private static bool CanBeGivenAValue(PhpExpr target) => target is PhpVariable or PhpVariableVariable or PhpIndex or PhpProperty or PhpStaticProperty or PhpArray;

    // ---- One value ----

    private PhpExpr Primary()
    {
        var start = Current;
        switch (start.Kind)
        {
            case PhpTokenKind.Variable:
                Take();
                return new PhpVariable(Span(start), start.Text);

            case PhpTokenKind.Number:
                Take();
                return new PhpLiteral(Span(start), start.Value is double ? LiteralKind.Real : LiteralKind.Integer, start.Value);

            case PhpTokenKind.Text:
                Take();
                return new PhpLiteral(Span(start), LiteralKind.Text, start.Value);

            case PhpTokenKind.Template or PhpTokenKind.Shell:
                Take();
                return new PhpTemplate(Span(start), Parts(start), start.Kind == PhpTokenKind.Shell);

            case PhpTokenKind.Name:
                return Worded(start);

            case PhpTokenKind.Sign when start.Text == "(":
                Take();
                var inner = Expression();
                Expect(")");
                return inner;

            case PhpTokenKind.Sign when start.Text == "[":
                Take();
                var items = Items("]");
                return new PhpArray(From(start), items, IsAList: false);

            case PhpTokenKind.Sign when start.Text == "$":
                Take();
                PhpExpr name;
                if (Eat("{"))
                {
                    name = Expression();
                    Expect("}");
                }
                else name = Primary();
                return new PhpVariableVariable(From(start), name);

            case PhpTokenKind.Sign when start.Text == "#[":
                SkipAttributes();
                return Primary();
        }

        Refuse("a value");
        return Missing();
    }

    private List<PhpExpr> Parts(PhpToken text)
    {
        var parts = new List<PhpExpr>();
        foreach (var piece in text.Pieces)
        {
            if (piece.Code is null)
            {
                parts.Add(new PhpLiteral(Span(text), LiteralKind.Text, piece.Words));
                continue;
            }

            var end = piece.Code.Count > 0 ? piece.Code[^1] : text;
            var within = new PhpParser(file, [.. piece.Code, new PhpToken(PhpTokenKind.End, "", end.EndLine, end.EndColumn, end.EndLine, end.EndColumn)]) { _depth = _depth };
            parts.Add(within.Expression());
            if (within.Problem is null && !within.AtEnd) within.Refuse("the end of what is worked out in the text");
            Problem ??= within.Problem;
        }

        return parts;
    }

    private PhpExpr Worded(PhpToken start)
    {
        switch (start.Text.ToLowerInvariant())
        {
            case "true" or "\\true": Take(); return new PhpLiteral(Span(start), LiteralKind.Boolean, true);
            case "false" or "\\false": Take(); return new PhpLiteral(Span(start), LiteralKind.Boolean, false);
            case "null" or "\\null": Take(); return new PhpLiteral(Span(start), LiteralKind.Null, null);
            case "new": return Made(start);
            case "clone":
                Take();
                var written = _at;
                var copied = Expression(OfAPower);
                if (Problem is null || !IsAt(written, "(")) return new PhpClone(From(start), copied);
                (_at, Problem) = (written, null);
                var given = Arguments();
                return new PhpCall(From(start), new PhpName(Span(start), start.Text), given);

            case "array" when IsAhead(1, "("):
                Take();
                Take();
                var items = Items(")");
                return new PhpArray(From(start), items, IsAList: false);

            case "list" when IsAhead(1, "("):
                Take();
                Take();
                var places = Items(")");
                return new PhpArray(From(start), places, IsAList: true);

            case "isset" when IsAhead(1, "("):
                Take();
                Take();
                var tested = Several(")");
                return new PhpIsSet(From(start), tested);

            case "empty" when IsAhead(1, "("):
                Take();
                Take();
                var held = Expression();
                Expect(")");
                return new PhpIsEmpty(From(start), held);

            case "exit" or "die":
                Take();
                var codes = Is("(") ? Arguments() : [];
                return new PhpExit(From(start), codes is [var code, ..] ? code.Value : null);

            case "print":
                Take();
                var printed = Expression(OfAWord);
                return new PhpPrint(From(start), printed);

            case "include" or "include_once" or "require" or "require_once":
                Take();
                var included = Expression();
                return new PhpInclude(From(start), included, start.Text.EndsWith("_once", StringComparison.OrdinalIgnoreCase), start.Text.StartsWith("require", StringComparison.OrdinalIgnoreCase));

            case "throw":
                Take();
                var thrown = Expression();
                return new PhpThrow(From(start), thrown);

            case "yield": return Yielded(start);
            case "match" when IsAhead(1, "("): return Matched(start);
            case "function" or "fn": return Closure(start, isStatic: false);

            case "static" when At(1) is { Kind: PhpTokenKind.Name } next && next.Text.ToLowerInvariant() is "function" or "fn":
                Take();
                return Closure(start, isStatic: true);
        }

        if (StartsAStatement.Contains(start.Text))
        {
            Refuse("a value");
            return Missing();
        }

        return NameHere();
    }

    /// <summary>Words PHP keeps for the start of a statement, which are never a constant's or a function's name.</summary>
    private static readonly HashSet<string> StartsAStatement = new(StringComparer.OrdinalIgnoreCase)
    {
        "if", "else", "elseif", "endif", "while", "endwhile", "do", "for", "endfor", "foreach", "endforeach", "switch", "endswitch", "case", "default", "break", "continue",
        "return", "try", "catch", "finally", "echo", "global", "unset", "use", "namespace", "class", "interface", "trait", "abstract", "final", "extends", "implements", "const",
        "declare", "enddeclare", "goto", "as", "insteadof", "public", "protected", "private", "var",
    };

    private PhpName NameHere()
    {
        var token = Take();
        if (token.Kind != PhpTokenKind.Name) Problem ??= $"line {token.Line}: expected a name but found {Shown(token)}";
        return new PhpName(Span(token), token.Text);
    }

    private static readonly HashSet<string> StartsAValue = new(StringComparer.Ordinal) { "(", "[", "$", "-", "+", "!", "~", "@", "++", "--", "#[" };

    private PhpYield Yielded(PhpToken start)
    {
        Take();
        if (IsWord("from"))
        {
            Take();
            var all = Expression(OfAWord);
            return new PhpYield(From(start), null, all, All: true);
        }

        if (Current.Kind == PhpTokenKind.End || Current.Kind == PhpTokenKind.Sign && !StartsAValue.Contains(Current.Text)) return new PhpYield(From(start), null, null, All: false);
        var value = Expression(OfAWord);
        if (!Eat("=>")) return new PhpYield(From(start), null, value, All: false);
        var kept = Expression(OfAWord);
        return new PhpYield(From(start), value, kept, All: false);
    }

    private PhpMatch Matched(PhpToken start)
    {
        Take();
        Expect("(");
        var subject = Expression();
        Expect(")");
        Expect("{");

        var arms = new List<PhpMatchArm>();
        while (!Is("}") && Reading() && !AtEnd)
        {
            var first = Current;
            List<PhpExpr>? values = null;
            if (IsWord("default") && (IsAhead(1, "=>") || IsAhead(1, ",")))
            {
                Take();
                Eat(",");
                Expect("=>");
            }
            else values = Several("=>");

            var gives = Expression();
            arms.Add(new PhpMatchArm(From(first), values, gives));
            if (!Eat(",")) break;
        }

        Expect("}");
        return new PhpMatch(From(start), subject, arms);
    }

    private PhpClosure Closure(PhpToken start, bool isStatic)
    {
        var isArrow = Take().Text.Equals("fn", StringComparison.OrdinalIgnoreCase);
        var givesAReference = Eat("&");
        var parameters = Parameters();
        var uses = new List<(string, bool)>();
        if (!isArrow && IsWord("use"))
        {
            Take();
            Expect("(");
            while (!Is(")") && Reading() && !AtEnd)
            {
                var byReference = Eat("&");
                var name = Take();
                if (name.Kind != PhpTokenKind.Variable) Problem ??= $"line {name.Line}: expected a variable but found {Shown(name)}";
                uses.Add((name.Text, byReference));
                if (!Eat(",")) break;
            }

            Expect(")");
        }

        var returns = Eat(":") ? Type() : null;
        IReadOnlyList<PhpStatement> body;
        if (isArrow)
        {
            Expect("=>");
            var given = Current;
            var value = Expression();
            body = [new PhpReturn(From(given), value)];
        }
        else body = Braced();

        var function = new PhpFunction(From(start), "", parameters, returns, body) { IsStatic = isStatic, GivesAReference = givesAReference };
        return new PhpClosure(From(start), function, uses, isArrow, isStatic);
    }

    private PhpExpr Made(PhpToken start)
    {
        Take();
        SkipAttributes();

        var isReadOnly = IsWord("readonly") && IsWordAhead(1, "class");
        if (isReadOnly) Take();
        if (IsWord("class"))
        {
            var opens = Take();
            var given = Is("(") ? Arguments() : [];
            var written = ClassBody(opens, $"class@anonymous at line {opens.Line}", PhpClassKind.Class, isFinal: true);
            return new PhpNew(From(start), new PhpName(Span(opens), written.Name), given ?? []) { Written = written };
        }

        PhpExpr type;
        if (Eat("("))
        {
            type = Expression();
            Expect(")");
        }
        else type = Followed(callsToo: false);

        var arguments = Is("(") ? Arguments() : [];
        return new PhpNew(From(start), type, arguments ?? []);
    }

    // ---- What follows a value ----

    /// <summary>Reads on through <c>[key]</c>, <c>-&gt;name</c>, <c>::name</c> and calls.</summary>
    /// <param name="callsToo">False for the class after <c>new</c> and <c>instanceof</c>, whose brackets are not a call of it.</param>
    private PhpExpr Followed(bool callsToo)
    {
        var start = Current;
        var value = Primary();
        while (Reading() && Current.Kind == PhpTokenKind.Sign)
        {
            switch (Current.Text)
            {
                case "[":
                    Take();
                    if (Eat("]"))
                    {
                        value = new PhpIndex(From(start), value, null);
                        continue;
                    }

                    var key = Expression();
                    Expect("]");
                    value = new PhpIndex(From(start), value, key);
                    continue;

                case "->" or "?->":
                    var onlyIfThere = Take().Text == "?->";
                    var (part, worked) = MemberName();
                    if (!callsToo || !Is("("))
                    {
                        value = new PhpProperty(From(start), value, part, worked, onlyIfThere);
                        continue;
                    }

                    var given = Arguments();
                    value = new PhpMethodCall(From(start), value, part, worked, given, onlyIfThere);
                    continue;

                case "::":
                    Take();
                    value = OfAClass(start, value, callsToo);
                    continue;

                case "(" when callsToo:
                    var arguments = Arguments();
                    value = new PhpCall(From(start), value, arguments);
                    continue;
            }

            break;
        }

        return value;
    }

    private PhpExpr OfAClass(PhpToken start, PhpExpr type, bool callsToo)
    {
        if (Current.Kind == PhpTokenKind.Variable)
        {
            var name = Take();
            if (!callsToo || !Is("(")) return new PhpStaticProperty(From(start), type, name.Text, null);
            var given = Arguments();
            return new PhpStaticCall(From(start), type, null, new PhpVariable(Span(name), name.Text), given);
        }

        if (Is("$"))
        {
            var worked = Primary();
            return new PhpStaticProperty(From(start), type, null, worked);
        }

        var (part, computed) = MemberName();
        if (!callsToo || !Is("(")) return new PhpClassConstant(From(start), type, part, computed);
        var arguments = Arguments();
        return new PhpStaticCall(From(start), type, part, computed, arguments);
    }

    /// <summary>The name after an arrow: any word at all, or one worked out - <c>$this-&gt;$field</c>, <c>$this-&gt;{'a' . $n}</c>.</summary>
    private (string? Name, PhpExpr? Worked) MemberName()
    {
        if (Current.Kind == PhpTokenKind.Name) return (Take().Text, null);
        if (Current.Kind == PhpTokenKind.Variable || Is("$")) return (null, Primary());
        if (Eat("{"))
        {
            var worked = Expression();
            Expect("}");
            return (null, worked);
        }

        Refuse("a name");
        return ("", null);
    }

    /// <summary>The arguments of a call, or null for <c>(...)</c>, which asks for the function itself.</summary>
    private List<PhpArgument>? Arguments()
    {
        Expect("(");
        if (Is("...") && IsAhead(1, ")"))
        {
            Take();
            Take();
            return null;
        }

        var arguments = new List<PhpArgument>();
        while (!Is(")") && Reading() && !AtEnd)
        {
            var start = Current;
            string? name = null;
            if (start.Kind == PhpTokenKind.Name && IsAhead(1, ":") && !IsAhead(1, "::"))
            {
                name = Take().Text;
                Take();
            }

            var spread = Eat("...");
            var value = Expression();
            arguments.Add(new PhpArgument(From(start), name, value, spread));
            if (!Eat(",")) break;
        }

        Expect(")");
        return arguments;
    }

    private List<PhpExpr> Several(string closes)
    {
        var values = new List<PhpExpr>();
        while (!Is(closes) && Reading() && !AtEnd)
        {
            values.Add(Expression());
            if (!Eat(",")) break;
        }

        Expect(closes);
        return values;
    }

    private List<PhpItem?> Items(string closes)
    {
        var items = new List<PhpItem?>();
        while (!Is(closes) && Reading() && !AtEnd)
        {
            if (Eat(","))
            {
                items.Add(null);
                continue;
            }

            var start = Current;
            var spread = Eat("...");
            var byReference = Eat("&");
            var value = Expression();
            PhpExpr? key = null;
            if (Eat("=>"))
            {
                key = value;
                byReference = Eat("&");
                value = Expression();
            }

            items.Add(new PhpItem(From(start), key, value, byReference, spread));
            if (!Eat(",")) break;
        }

        Expect(closes);
        return items;
    }
}
