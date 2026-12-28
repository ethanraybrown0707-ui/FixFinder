using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Frontends;

/// <summary>
/// Reads PHP's tokens into its syntax tree, following PHP 8's own grammar and its table of which sign holds tighter. A file it
/// cannot follow to the end is refused whole, with the line it stopped at, rather than read in part.
/// </summary>
internal sealed partial class PhpParser(string file, IReadOnlyList<PhpToken> tokens)
{
    private const int MostNested = 400;
    private const int MostSteps = 20_000_000;

    private int _at;
    private int _depth;
    private int _steps;

    public string? Problem { get; private set; }

    public IReadOnlyList<PhpStatement> ParseFile()
    {
        var statements = new List<PhpStatement>();
        while (!AtEnd && Reading()) statements.Add(Statement());
        return Problem is null ? statements : [];
    }

    // ---- Tokens ----

    private bool AtEnd => Current.Kind == PhpTokenKind.End;

    private PhpToken Current => tokens[Math.Min(_at, tokens.Count - 1)];

    private PhpToken? At(int ahead) => _at + ahead < tokens.Count ? tokens[_at + ahead] : null;

    private PhpToken Take() => tokens[Math.Min(_at++, tokens.Count - 1)];

    private bool Reading()
    {
        if (Problem is not null) return false;
        if (++_steps <= MostSteps) return true;
        Problem = $"line {Current.Line}: Axiom could not read this file";
        return false;
    }

    private bool Is(string sign) => Current.Kind == PhpTokenKind.Sign && Current.Text == sign;

    private bool IsAhead(int ahead, string sign) => At(ahead) is { Kind: PhpTokenKind.Sign } token && token.Text == sign;

    private bool IsAt(int place, string sign) => place < tokens.Count && tokens[place] is { Kind: PhpTokenKind.Sign } token && token.Text == sign;

    private bool IsWord(string word) => IsWordAhead(0, word);

    private bool IsWordAhead(int ahead, string word) => At(ahead) is { Kind: PhpTokenKind.Name } token && token.Text.Equals(word, StringComparison.OrdinalIgnoreCase);

    private bool Eat(string sign)
    {
        if (!Is(sign)) return false;
        _at++;
        return true;
    }

    private bool EatWord(string word)
    {
        if (!IsWord(word)) return false;
        _at++;
        return true;
    }

    private void Expect(string sign)
    {
        if (!Eat(sign)) Refuse(sign);
    }

    private void ExpectWord(string word)
    {
        if (!EatWord(word)) Refuse(word);
    }

    private void Refuse(string expected) => Problem ??= $"line {Current.Line}: expected {expected} but found {Shown(Current)}";

    private static string Shown(PhpToken token) => token.Kind switch
    {
        PhpTokenKind.End => "the end of the file",
        PhpTokenKind.Variable => "$" + token.Text,
        PhpTokenKind.Text or PhpTokenKind.Template => "a text",
        PhpTokenKind.Html => "what stands outside <?php",
        _ => token.Text,
    };

    private PhpLiteral Missing() => new(Span(Current), LiteralKind.Null, null);

    private SourceSpan Span(PhpToken token) => new(file, token.Line, token.Column, token.EndLine, token.EndColumn);

    private SourceSpan From(PhpToken start)
    {
        var last = tokens[Math.Clamp(_at - 1, 0, tokens.Count - 1)];
        return new SourceSpan(file, start.Line, start.Column, last.EndLine, last.EndColumn);
    }

    private void EndStatement()
    {
        if (!AtEnd && Current.Kind != PhpTokenKind.Html) Expect(";");
    }

    private void SkipAttributes()
    {
        while (Eat("#["))
        {
            for (var open = 1; open > 0 && Reading() && !AtEnd;)
            {
                var token = Take();
                if (token.Kind == PhpTokenKind.Sign && token.Text is "[" or "#[") open++;
                if (token.Kind == PhpTokenKind.Sign && token.Text == "]") open--;
            }
        }
    }

    // ---- Statements ----

    private IReadOnlyList<PhpStatement> Braced()
    {
        Expect("{");
        var body = new List<PhpStatement>();
        while (!Is("}") && Reading() && !AtEnd) body.Add(Statement());
        Expect("}");
        return body;
    }

    /// <summary>What a condition or a loop runs: a block, one statement, or everything from a <c>:</c> to one of the words that ends it.</summary>
    private IReadOnlyList<PhpStatement> Ran(params string[] ends)
    {
        if (!Eat(":")) return Is("{") ? Braced() : [Statement()];
        var body = UpTo(ends);
        ExpectWord(ends[^1]);
        EndStatement();
        return body;
    }

    private List<PhpStatement> UpTo(params string[] ends)
    {
        var body = new List<PhpStatement>();
        while (!ends.Any(IsWord) && Reading() && !AtEnd) body.Add(Statement());
        return body;
    }

    private PhpStatement Statement()
    {
        if (_depth++ > MostNested) Problem ??= $"line {Current.Line}: this code is nested too deeply for Axiom to read";
        SkipAttributes();
        var start = Current;
        var statement = start.Kind switch
        {
            PhpTokenKind.Html => Printed(start),
            PhpTokenKind.Sign when start.Text == "{" => new PhpBlock(SourceSpan.None, Braced()),
            PhpTokenKind.Sign when start.Text == ";" => Nothing(),
            PhpTokenKind.Name when Declared(start) is { } item => new PhpDeclareItem(item.Span, item),
            PhpTokenKind.Name => Worded(start, start.Text.ToLowerInvariant()),
            _ => Done(start),
        };
        _depth--;
        return statement.Span.Line > 0 ? statement : statement with { Span = From(start) };
    }

    private PhpHtml Printed(PhpToken html)
    {
        Take();
        return new PhpHtml(Span(html));
    }

    private PhpBlock Nothing()
    {
        Take();
        return new PhpBlock(SourceSpan.None, []);
    }

    private PhpDo Done(PhpToken start)
    {
        var value = Expression();
        EndStatement();
        return new PhpDo(From(start), value);
    }

    private PhpStatement Worded(PhpToken start, string word)
    {
        switch (word)
        {
            case "echo":
                Take();
                var said = new List<PhpExpr>();
                do said.Add(Expression());
                while (Eat(","));
                EndStatement();
                return new PhpEcho(From(start), said);

            case "if": return Condition(start);

            case "while":
                Take();
                var holds = InBrackets();
                return new PhpWhile(SourceSpan.None, holds, Ran("endwhile"), TestsFirst: true);

            case "do":
                Take();
                var repeated = Is("{") ? Braced() : [Statement()];
                ExpectWord("while");
                var again = InBrackets();
                EndStatement();
                return new PhpWhile(From(start), again, repeated, TestsFirst: false);

            case "for":
                Take();
                Expect("(");
                var setup = Several(";");
                var conditions = Several(";");
                var step = Several(")");
                return new PhpFor(SourceSpan.None, setup, conditions, step, Ran("endfor"));

            case "foreach": return Walked();
            case "switch": return Switched();

            case "break" or "continue":
                Take();
                var levels = Current is { Kind: PhpTokenKind.Number, Value: long number } ? (int)Math.Clamp(number, 1, 1000) : 1;
                if (Current.Kind == PhpTokenKind.Number) Take();
                EndStatement();
                return new PhpLeave(From(start), word == "continue", levels);

            case "return":
                Take();
                var given = Is(";") || AtEnd || Current.Kind == PhpTokenKind.Html ? null : Expression();
                EndStatement();
                return new PhpReturn(From(start), given);

            case "try": return Tried();

            case "global":
                Take();
                var names = new List<string>();
                do
                {
                    if (Current.Kind == PhpTokenKind.Variable) names.Add(Take().Text);
                    else Expression();
                }
                while (Eat(","));
                EndStatement();
                return new PhpGlobal(From(start), names);

            case "static" when At(1)?.Kind == PhpTokenKind.Variable:
                Take();
                var kept = new List<(string, PhpExpr?)>();
                do
                {
                    var name = Take();
                    if (name.Kind != PhpTokenKind.Variable) Problem ??= $"line {name.Line}: expected a variable but found {Shown(name)}";
                    kept.Add((name.Text, Eat("=") ? Expression() : null));
                }
                while (Eat(","));
                EndStatement();
                return new PhpStatic(From(start), kept);

            case "unset" when IsAhead(1, "("):
                Take();
                Take();
                var forgotten = Several(")");
                EndStatement();
                return new PhpUnset(From(start), forgotten);

            case "goto":
                Take();
                var label = Take().Text;
                EndStatement();
                return new PhpGoto(From(start), label);

            case "declare" when IsAhead(1, "("):
                Take();
                Take();
                var rule = Take();
                Expect("=");
                var value = Expression();
                while (Eat(","))
                {
                    Take();
                    Expect("=");
                    Expression();
                }

                Expect(")");
                var declares = new PhpDeclareItem(From(start), new PhpDeclares(From(start), rule.Text.ToLowerInvariant(), value));
                if (Eat(";") || AtEnd) return declares;
                var within = Ran("enddeclare");
                return new PhpBlock(From(start), [declares, .. within]);
        }

        if (IsAhead(1, ":") && !StartsAStatement.Contains(word))
        {
            Take();
            Take();
            return new PhpLabel(From(start), start.Text);
        }

        return Done(start);
    }

    private PhpExpr InBrackets()
    {
        Expect("(");
        var value = Expression();
        Expect(")");
        return value;
    }

    private PhpIf Condition(PhpToken start)
    {
        Take();
        var holds = InBrackets();
        if (Eat(":"))
        {
            var then = UpTo("elseif", "else", "endif");
            var otherwise = OtherwiseInWords();
            return new PhpIf(From(start), holds, then, otherwise);
        }

        IReadOnlyList<PhpStatement> first = Is("{") ? Braced() : [Statement()];
        IReadOnlyList<PhpStatement> second = [];
        var next = Current;
        if (IsWord("elseif")) second = [Condition(next)];
        else if (EatWord("else")) second = Is("{") ? Braced() : [Statement()];
        return new PhpIf(From(start), holds, first, second);
    }

    /// <summary>What comes after the part of an <c>if (...):</c> that runs when it holds, to its <c>endif;</c>.</summary>
    private IReadOnlyList<PhpStatement> OtherwiseInWords()
    {
        var start = Current;
        if (EatWord("elseif"))
        {
            var holds = InBrackets();
            Expect(":");
            var then = UpTo("elseif", "else", "endif");
            var otherwise = OtherwiseInWords();
            return [new PhpIf(From(start), holds, then, otherwise)];
        }

        IReadOnlyList<PhpStatement> last = [];
        if (EatWord("else"))
        {
            Expect(":");
            last = UpTo("endif");
        }

        ExpectWord("endif");
        EndStatement();
        return last;
    }

    private PhpForEach Walked()
    {
        Take();
        Expect("(");
        var items = Expression();
        ExpectWord("as");
        var byReference = Eat("&");
        var value = Expression();
        PhpExpr? key = null;
        if (Eat("=>"))
        {
            key = value;
            byReference = Eat("&");
            value = Expression();
        }

        Expect(")");
        return new PhpForEach(SourceSpan.None, items, key, value, byReference, Ran("endforeach"));
    }

    private PhpSwitch Switched()
    {
        Take();
        var subject = InBrackets();
        var inWords = Eat(":");
        if (!inWords) Expect("{");
        Eat(";");

        var cases = new List<PhpCase>();
        while (!Is("}") && !IsWord("endswitch") && Reading() && !AtEnd)
        {
            if (Current.Kind == PhpTokenKind.Html && string.IsNullOrWhiteSpace(Current.Text) && cases.Count == 0)
            {
                Take();
                continue;
            }

            var start = Current;
            PhpExpr? label = null;
            if (EatWord("case")) label = Expression();
            else ExpectWord("default");
            if (!Eat(":")) Expect(";");

            var body = new List<PhpStatement>();
            while (!Is("}") && !IsWord("case") && !IsWord("endswitch") && !(IsWord("default") && (IsAhead(1, ":") || IsAhead(1, ";"))) && Reading() && !AtEnd) body.Add(Statement());
            cases.Add(new PhpCase(From(start), label, body));
        }

        if (inWords)
        {
            ExpectWord("endswitch");
            EndStatement();
        }
        else Expect("}");
        return new PhpSwitch(SourceSpan.None, subject, cases);
    }

    private PhpTry Tried()
    {
        Take();
        var body = Braced();
        var catches = new List<PhpCatch>();
        while (IsWord("catch") && Reading())
        {
            var start = Take();
            Expect("(");
            var types = new List<string>();
            do types.Add(NameHere().Last);
            while (Eat("|"));
            var variable = Current.Kind == PhpTokenKind.Variable ? Take().Text : null;
            Expect(")");
            var handled = Braced();
            catches.Add(new PhpCatch(From(start), types, variable, handled));
        }

        var last = EatWord("finally") ? Braced() : [];
        return new PhpTry(SourceSpan.None, body, catches, last);
    }

    // ---- What a file declares ----

    private static readonly HashSet<string> Modifiers = new(StringComparer.OrdinalIgnoreCase) { "public", "protected", "private", "static", "abstract", "final", "readonly", "var" };

    /// <summary>The function, class, namespace, <c>use</c> or constant that starts here, or null for a statement of another kind.</summary>
    private PhpItemDeclared? Declared(PhpToken start)
    {
        switch (start.Text.ToLowerInvariant())
        {
            case "function" when At(1) is { Kind: PhpTokenKind.Name } || IsAhead(1, "&") && At(2) is { Kind: PhpTokenKind.Name }:
                Take();
                return Function(start, []);

            case "abstract" or "final" or "class" or "readonly" when ClassAhead():
                var isFinal = false;
                while (!IsWord("class")) isFinal |= Take().Text.Equals("final", StringComparison.OrdinalIgnoreCase);
                Take();
                return ClassBody(start, NameHere().Name, PhpClassKind.Class, isFinal);

            case "interface" when At(1) is { Kind: PhpTokenKind.Name }:
                Take();
                return ClassBody(start, NameHere().Name, PhpClassKind.Interface, isFinal: false);

            case "trait" when At(1) is { Kind: PhpTokenKind.Name }:
                Take();
                return ClassBody(start, NameHere().Name, PhpClassKind.Trait, isFinal: false);

            case "enum" when At(1) is { Kind: PhpTokenKind.Name } next && next.Text.ToLowerInvariant() is not ("extends" or "implements"):
                Take();
                return ClassBody(start, NameHere().Name, PhpClassKind.Enum, isFinal: true);

            case "namespace" when !IsAhead(1, "("):
                Take();
                var name = Current.Kind == PhpTokenKind.Name ? NameHere().Name : "";
                if (!Is("{")) EndStatement();
                return new PhpNamespace(From(start), name);

            case "use": return Used(start);

            case "const":
                Take();
                var constant = Constants(start);
                return constant;
        }

        return null;
    }

    private bool ClassAhead()
    {
        for (var ahead = 0; At(ahead) is { Kind: PhpTokenKind.Name } word; ahead++)
        {
            if (word.Text.Equals("class", StringComparison.OrdinalIgnoreCase)) return At(ahead + 1) is { Kind: PhpTokenKind.Name };
            if (word.Text.ToLowerInvariant() is not ("abstract" or "final" or "readonly")) return false;
        }

        return false;
    }

    private PhpConstant Constants(PhpToken start)
    {
        PhpConstant? first = null;
        do
        {
            var name = Take();
            Expect("=");
            var value = Expression();
            first ??= new PhpConstant(From(start), name.Text, value);
            if (!ReferenceEquals(first.Value, value)) _more.Add(new PhpConstant(From(start), name.Text, value));
        }
        while (Eat(","));
        EndStatement();
        return first;
    }

    /// <summary>Constants and names a line declares after its first.</summary>
    private readonly List<PhpItemDeclared> _more = [];

    public IReadOnlyList<PhpItemDeclared> AlsoDeclared => _more;

    private PhpUse Used(PhpToken start)
    {
        Take();
        var what = IsWord("function") || IsWord("const") ? Take().Text.ToLowerInvariant() : "";
        PhpUse? first = null;
        do
        {
            var path = NameHere().Name;
            if (Eat("\\") || Is("{"))
            {
                Expect("{");
                while (!Is("}") && Reading() && !AtEnd)
                {
                    var own = IsWord("function") || IsWord("const") ? Take().Text.ToLowerInvariant() : what;
                    Brought($"{path.TrimEnd('\\')}\\{NameHere().Name}", own);
                    if (!Eat(",")) break;
                }

                Expect("}");
            }
            else Brought(path, what);
        }
        while (Eat(","));
        EndStatement();
        return first ?? new PhpUse(From(start), "", "", what);

        void Brought(string path, string kind)
        {
            var name = EatWord("as") ? NameHere().Name : path[(path.LastIndexOf('\\') + 1)..];
            var use = new PhpUse(From(start), name, path.TrimStart('\\'), kind);
            if (first is null) first = use;
            else _more.Add(use);
        }
    }

    private PhpType Type()
    {
        var start = Current;
        var names = new List<string>();
        var allOfThem = false;
        if (Eat("?")) names.Add("null");
        while (Reading())
        {
            if (Eat("("))
            {
                names.AddRange(Type().Names);
                Expect(")");
            }
            else names.Add(TypeName(NameHere()));

            if (Eat("|")) continue;
            if (!Is("&") || At(1) is { Kind: PhpTokenKind.Variable } || IsAhead(1, "...")) break;
            Take();
            allOfThem = true;
        }

        return new PhpType(From(start), names) { IsAllOfThem = allOfThem };
    }

    private static readonly HashSet<string> OwnTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "int", "float", "string", "bool", "array", "callable", "iterable", "object", "mixed", "null", "void", "never", "false", "true", "self", "static", "parent",
    };

    private static string TypeName(PhpName name) => OwnTypes.Contains(name.Name) ? name.Name.ToLowerInvariant() : name.Last;

    private List<PhpParameter> Parameters()
    {
        Expect("(");
        var parameters = new List<PhpParameter>();
        while (!Is(")") && Reading() && !AtEnd)
        {
            SkipAttributes();
            var start = Current;
            var isAProperty = false;
            while (Current.Kind == PhpTokenKind.Name && Modifiers.Contains(Current.Text))
            {
                Take();
                SkipWhoMaySet();
                isAProperty = true;
            }

            var type = Current.Kind == PhpTokenKind.Variable || Is("&") || Is("...") ? null : Type();
            var byReference = Eat("&");
            var takesTheRest = Eat("...");
            var name = Take();
            if (name.Kind != PhpTokenKind.Variable) Problem ??= $"line {name.Line}: expected a variable but found {Shown(name)}";
            var starting = Eat("=") ? Expression() : null;
            if (Is("{")) SkipBraces();
            parameters.Add(new PhpParameter(From(start), name.Text, type, starting, byReference, takesTheRest) { IsAProperty = isAProperty });
            if (!Eat(",")) break;
        }

        Expect(")");
        return parameters;
    }

    /// <summary>The <c>(set)</c> of <c>private(set)</c>.</summary>
    private void SkipWhoMaySet()
    {
        if (!Is("(") || !IsWordAhead(1, "set") || !IsAhead(2, ")")) return;
        _at += 3;
    }

    private void SkipBraces()
    {
        Expect("{");
        for (var open = 1; open > 0 && Reading() && !AtEnd;)
        {
            var token = Take();
            if (token.Kind != PhpTokenKind.Sign) continue;
            if (token.Text == "{") open++;
            if (token.Text == "}") open--;
        }
    }

    private PhpFunction Function(PhpToken start, IReadOnlyCollection<string> modifiers)
    {
        var givesAReference = Eat("&");
        var name = Take();
        if (name.Kind != PhpTokenKind.Name) Problem ??= $"line {name.Line}: expected a function's name but found {Shown(name)}";
        var parameters = Parameters();
        var returns = Eat(":") ? Type() : null;
        IReadOnlyList<PhpStatement>? body = null;
        if (Is("{")) body = Braced();
        else EndStatement();
        return new PhpFunction(From(start), name.Text, parameters, returns, body)
        {
            IsStatic = modifiers.Contains("static"),
            IsPrivate = modifiers.Contains("private"),
            IsFinal = modifiers.Contains("final"),
            GivesAReference = givesAReference,
        };
    }

    private PhpClass ClassBody(PhpToken start, string name, PhpClassKind kind, bool isFinal)
    {
        var bases = new List<string>();
        if (kind == PhpClassKind.Enum && Eat(":")) Type();
        while (IsWord("extends") || IsWord("implements"))
        {
            Take();
            do bases.Add(NameHere().Last);
            while (Eat(","));
        }

        Expect("{");
        var (fields, methods, constants, traits, cases) = (new List<PhpField>(), new List<PhpFunction>(), new List<PhpConstant>(), new List<string>(), new List<string>());
        while (!Is("}") && Reading() && !AtEnd)
        {
            SkipAttributes();
            var from = Current;
            if (EatWord("use"))
            {
                do traits.Add(NameHere().Last);
                while (Eat(","));
                if (Is("{")) SkipBraces();
                else EndStatement();
                continue;
            }

            if (kind == PhpClassKind.Enum && EatWord("case"))
            {
                cases.Add(Take().Text);
                if (Eat("=")) Expression();
                EndStatement();
                continue;
            }

            var modifiers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            while (Current.Kind == PhpTokenKind.Name && Modifiers.Contains(Current.Text))
            {
                modifiers.Add(Take().Text);
                SkipWhoMaySet();
            }

            if (EatWord("function")) methods.Add(Function(from, modifiers));
            else if (EatWord("const"))
            {
                if (!IsAhead(1, "=")) Type();
                var already = _more.Count;
                constants.Add(Constants(from));
                constants.AddRange(_more.Skip(already).Cast<PhpConstant>());
                _more.RemoveRange(already, _more.Count - already);
            }
            else Fields(from, modifiers, fields);
        }

        Expect("}");
        return new PhpClass(From(start), name, kind, bases, fields, methods, constants) { Traits = traits, Cases = cases, IsFinal = isFinal };
    }

    private void Fields(PhpToken start, IReadOnlyCollection<string> modifiers, List<PhpField> fields)
    {
        var type = Current.Kind == PhpTokenKind.Variable ? null : Type();
        do
        {
            var name = Take();
            if (name.Kind != PhpTokenKind.Variable) Problem ??= $"line {name.Line}: expected a property's name but found {Shown(name)}";
            var initial = Eat("=") ? Expression() : null;
            var runsCode = Is("{");
            if (runsCode) SkipBraces();
            fields.Add(new PhpField(From(start), name.Text, type, initial, modifiers.Contains("static")) { RunsCode = runsCode });
            if (runsCode) return;
        }
        while (Eat(",") && Reading());
        EndStatement();
    }
}
