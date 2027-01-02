using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Frontends;

/// <summary>
/// Reads Swift's tokens into a tree. Swift tells by the space around a sign whether it stands before a value, after one or between
/// two, and by its line whether a bracket belongs to what comes before it. Held against Swift's own parser.
/// </summary>
internal sealed partial class SwiftParser
{
    /// <summary>How deep brackets, blocks and expressions may be nested: past it a file is refused rather than the stack overflowed.</summary>
    private const int DeepestNesting = 160;

    private sealed class CannotRead(int line, string what) : Exception($"line {line}: {what}");

    /// <summary>The words Swift keeps to itself, which nothing can be called unless it is written between backquotes.</summary>
    private static readonly HashSet<string> Kept = new(StringComparer.Ordinal)
    {
        "associatedtype", "class", "deinit", "enum", "extension", "func", "import", "init", "inout", "let", "operator", "precedencegroup", "protocol", "struct",
        "subscript", "typealias", "var", "fileprivate", "internal", "private", "public", "static", "defer", "if", "guard", "do", "repeat", "else", "for", "in",
        "while", "return", "break", "continue", "fallthrough", "switch", "case", "default", "where", "catch", "throw", "as", "Any", "false", "is", "nil",
        "rethrows", "super", "self", "Self", "true", "try", "throws",
    };

    private static readonly HashSet<string> WordsBeforeADeclaration = new(StringComparer.Ordinal)
    {
        "public", "private", "fileprivate", "internal", "open", "package", "static", "class", "final", "override", "required", "convenience", "mutating",
        "nonmutating", "lazy", "weak", "unowned", "dynamic", "optional", "indirect", "prefix", "postfix", "infix", "nonisolated", "isolated", "distributed",
        "consuming", "borrowing", "async", "__consuming", "__owned", "_const", "sending",
    };

    private static readonly HashSet<string> WordsThatDeclare = new(StringComparer.Ordinal)
    {
        "let", "var", "func", "class", "struct", "enum", "protocol", "extension", "import", "typealias", "associatedtype", "init", "deinit", "subscript",
        "operator", "precedencegroup",
    };

    private readonly string _file;
    private readonly List<SwiftToken> _tokens;
    private readonly HashSet<string> _mayBeAnything;
    private readonly SwiftSigns _signs;
    private int _at;
    private int _depth;

    /// <summary>Whether what is read stands before a {, as an if's question does: a { there starts the if's block and no closure.</summary>
    private bool _stopsAtABrace;

    /// <summary>Whether what is read is a pattern, where let n and is Dog may stand in the place of a value.</summary>
    private bool _isAPattern;

    public SwiftParser(string file, IReadOnlyList<SwiftToken> tokens, IReadOnlyCollection<string> mayBeAnything, SwiftSigns? signs = null)
    {
        (_file, _tokens) = (file, [.. tokens]);
        _mayBeAnything = new HashSet<string>(mayBeAnything, StringComparer.Ordinal) { "Element", "Key", "Value", "Wrapped", "Self", "Output", "Success" };
        _signs = signs ?? SwiftSigns.In(tokens);
    }

    /// <summary>Why the file could not be read, or null when it was.</summary>
    public string? Problem { get; private set; }

    public IReadOnlyList<SwiftNode> ParseFile()
    {
        try
        {
            var read = Statements(() => Now.Kind == SwiftTokenKind.End);
            return read;
        }
        catch (CannotRead cannot)
        {
            Problem = cannot.Message;
            return [];
        }
    }

    // ---- Tokens ----

    private SwiftToken Now => _tokens[_at];

    private SwiftToken Ahead(int by = 1) => _tokens[Math.Min(_at + by, _tokens.Count - 1)];

    private SwiftToken Before => _tokens[Math.Max(_at - 1, 0)];

    private SwiftToken Take() => _tokens[_at < _tokens.Count - 1 ? _at++ : _at];

    private static bool IsSign(SwiftToken token, string sign) => token.Kind == SwiftTokenKind.Sign && token.Text == sign;

    private bool IsSign(string sign) => IsSign(Now, sign);

    private static bool IsWord(SwiftToken token, string word) => token.Kind == SwiftTokenKind.Name && !token.IsQuoted && token.Text == word;

    private bool IsWord(string word) => IsWord(Now, word);

    private static bool IsName(SwiftToken token) => token.Kind == SwiftTokenKind.Name && (token.IsQuoted || !Kept.Contains(token.Text));

    private bool IsDirective(string word) => Now.Kind == SwiftTokenKind.Directive && Now.Text == word;

    private bool TakeSign(string sign)
    {
        if (!IsSign(sign)) return false;
        _at++;
        return true;
    }

    private bool TakeWord(string word)
    {
        if (!IsWord(word)) return false;
        _at++;
        return true;
    }

    private void Need(string sign)
    {
        if (!TakeSign(sign)) throw Unexpected($"'{sign}'");
    }

    private void NeedWord(string word)
    {
        if (!TakeWord(word)) throw Unexpected($"'{word}'");
    }

    private SwiftToken NeedName()
    {
        if (!IsName(Now)) throw Unexpected("a name");
        return Take();
    }

    /// <summary>Whether a sign starts with this one, which stands by itself: the &gt; of &gt;? and of &gt;&gt;.</summary>
    private bool StartsWithSign(char sign) => Now.Kind == SwiftTokenKind.Sign && Now.Text[0] == sign;

    /// <summary>Takes the first letter of a sign, and leaves what is after it as a sign of its own.</summary>
    private void TakeFirstOf(char sign)
    {
        if (!StartsWithSign(sign)) throw Unexpected($"'{sign}'");
        var token = Now;
        if (token.Text.Length == 1) _at++;
        else _tokens[_at] = token with { Text = token.Text[1..], Column = token.Column + 1, OnNewLine = false, LeftBound = true };
    }

    private CannotRead Unexpected(string wanted) =>
        new(Now.Line, Now.Kind == SwiftTokenKind.End ? $"the file ends where Axiom expected {wanted}" : $"Axiom expected {wanted} and met '{Shortened(Now.Text)}'");

    private static string Shortened(string text) => text.IndexOf('\n') is > 0 and var end ? text[..end].TrimEnd() + "..." : text;

    private SourceSpan SpanOf(SwiftToken token) => new(_file, token.Line, token.Column, token.EndLine, token.EndColumn);

    private SourceSpan SpanFrom(SwiftToken first) => new(_file, first.Line, first.Column, Before.EndLine, Before.EndColumn);

    private SourceSpan SpanFrom(SourceSpan first) => first with { EndLine = Before.EndLine, EndColumn = Before.EndColumn };

    private T Nested<T>(Func<T> read)
    {
        if (++_depth > DeepestNesting) throw new CannotRead(Now.Line, "this is nested too deep for Axiom to read");
        try
        {
            return read();
        }
        finally
        {
            _depth--;
        }
    }

    /// <summary>Reads what stands inside brackets or braces, where a { may start a closure again.</summary>
    private T Inside<T>(Func<T> read, bool stopsAtABrace = false, bool? isAPattern = null)
    {
        var (stopped, pattern) = (_stopsAtABrace, _isAPattern);
        (_stopsAtABrace, _isAPattern) = (stopsAtABrace, isAPattern ?? _isAPattern);
        try
        {
            return Nested(read);
        }
        finally
        {
            (_stopsAtABrace, _isAPattern) = (stopped, pattern);
        }
    }

    /// <summary>The place after the bracket that closes the one at a place, or the end of the file where none does.</summary>
    private int PastTheBracketAt(int at)
    {
        var open = 0;
        for (; at < _tokens.Count - 1; at++)
        {
            if (_tokens[at].Kind != SwiftTokenKind.Sign) continue;
            if (_tokens[at].Text is "(" or "[" or "{") open++;
            else if (_tokens[at].Text is ")" or "]" or "}" && --open == 0) return at + 1;
        }

        return at;
    }

    private string Written(int from, int to) => string.Concat(_tokens.Skip(from).Take(to - from).Select(token => token.Text));

    // ---- What stands in a block ----

    private SwiftBlock Block()
    {
        var first = Now;
        Need("{");
        var statements = Inside(() => Statements(() => IsSign("}")), isAPattern: false);
        Need("}");
        return new SwiftBlock(SpanFrom(first), statements);
    }

    private List<SwiftNode> Statements(Func<bool> ends)
    {
        var statements = new List<SwiftNode>();
        while (!ends())
        {
            if (Now.Kind == SwiftTokenKind.End) throw Unexpected("'}'");
            if (TakeSign(";")) continue;

            var before = _at;
            statements.Add(Statement());
            if (_at == before) throw Unexpected("a statement");

            if (!ends() && !IsSign(";") && !Now.OnNewLine && Now.Kind != SwiftTokenKind.End && Before.Kind != SwiftTokenKind.Directive)
                throw new CannotRead(Now.Line, $"Axiom expected the line to end before '{Shortened(Now.Text)}'");
        }

        return statements;
    }

    private SwiftNode Statement() => Nested<SwiftNode>(() =>
    {
        if (Now.Kind == SwiftTokenKind.Directive) return Directive(() => HoldsOnlyAttributes() ? [] : Statements(IsAWaysEnd));
        if (StartsADeclaration(_at, isAMember: false)) return Declaration(isAMember: false);

        var first = Now;
        if (first.Kind == SwiftTokenKind.Name && !first.IsQuoted)
        {
            switch (first.Text)
            {
                // if ready { 1 } else { 2 } may be the whole of what a function gives, and nothing can follow it.
                case "if" or "switch" or "do":
                    return StatementWithAValue();

                case "guard":
                    _at++;
                    var conditions = Conditions();
                    NeedWord("else");
                    var leaves = Block();
                    return new SwiftGuard(SpanFrom(first), conditions, leaves);

                case "while":
                    _at++;
                    var asked = Conditions();
                    var does = Block();
                    return new SwiftWhile(SpanFrom(first), asked, does);

                case "repeat" when IsSign(Ahead(), "{"):
                    _at++;
                    var body = Block();
                    NeedWord("while");
                    var again = Expression();
                    return new SwiftRepeat(SpanFrom(first), body, again);

                case "for":
                    return For();

                case "defer":
                    _at++;
                    var last = Block();
                    return new SwiftDefer(SpanFrom(first), last);

                case "return":
                    _at++;
                    var given = GivesAValue() ? Expression() : null;
                    return new SwiftReturn(SpanFrom(first), given);

                case "throw":
                    _at++;
                    var thrown = Expression();
                    return new SwiftThrow(SpanFrom(first), thrown);

                case "break" or "continue" or "fallthrough":
                    _at++;
                    var label = first.Text != "fallthrough" && !Now.OnNewLine && IsName(Now) ? Take().Text : null;
                    return new SwiftLeave(SpanFrom(first), first.Text, label);

                case "yield" or "discard" when !Ahead().OnNewLine && (IsSign(Ahead(), "&") || Ahead().Kind == SwiftTokenKind.Name && !IsWord(Ahead(), "in") && !IsWord(Ahead(), "as") && !IsWord(Ahead(), "is")):
                    _at++;
                    var yielded = Expression();
                    return new SwiftWorded(SpanFrom(first), first.Text, yielded);
            }

            if (IsName(first) && IsSign(Ahead(), ":") && (IsWord(Ahead(2), "for") || IsWord(Ahead(2), "while") || IsWord(Ahead(2), "repeat") || IsWord(Ahead(2), "switch") || IsWord(Ahead(2), "if") || IsWord(Ahead(2), "do")))
            {
                _at += 2;
                var labelled = Statement();
                return new SwiftLabelled(SpanFrom(first), first.Text, labelled);
            }
        }

        return Expression();
    });

    /// <summary>Whether a return has a value after it: on its own line, or on the next, which Swift takes for its value as well.</summary>
    private bool GivesAValue() => Now.Kind != SwiftTokenKind.End && Now.Kind != SwiftTokenKind.Directive && !IsSign("}") && !IsSign(";") && !StartsADeclaration(_at, isAMember: false) &&
        !(Now.Kind == SwiftTokenKind.Name && !Now.IsQuoted && (Now.Text is "guard" or "while" or "for" or "defer" or "return" or "throw" or "break" or "continue" or "fallthrough" or "case" or "default" or "repeat" ||
                                                               Now.OnNewLine && Now.Text is "if" or "switch" or "do"));

    private SwiftExpr StatementWithAValue()
    {
        var first = Take();
        switch (first.Text)
        {
            case "if":
                var conditions = Conditions();
                var then = Block();
                SwiftExpr? otherwise = null;
                if (TakeWord("else")) otherwise = IsWord("if") ? Nested(StatementWithAValue) : Block();
                return new SwiftIf(SpanFrom(first), conditions, then, otherwise);

            case "switch":
                var subject = Inside(Expression, stopsAtABrace: true, isAPattern: false);
                Need("{");
                var cases = Inside(() => Cases(() => IsSign("}")), isAPattern: false);
                Need("}");
                return new SwiftSwitch(SpanFrom(first), subject, cases);

            default:
                if (TakeWord("throws") && TakeSign("("))
                {
                    TypeName();
                    Need(")");
                }

                var body = Block();
                var catches = new List<SwiftCase>();
                while (IsWord("catch"))
                {
                    var caught = Take();
                    var labels = IsSign("{") ? [] : Inside(Labels, stopsAtABrace: true, isAPattern: true);
                    var does = Block();
                    catches.Add(new SwiftCase(SpanFrom(caught), labels, does));
                }

                return new SwiftDo(SpanFrom(first), body, catches);
        }
    }

    private List<SwiftCase> Cases(Func<bool> ends)
    {
        var cases = new List<SwiftCase>();
        while (!ends())
        {
            if (Now.Kind == SwiftTokenKind.Directive)
            {
                cases.AddRange(Ways(() => Cases(IsAWaysEnd)).Read);
                continue;
            }

            var first = Now;
            while (IsSign("@")) Attribute();

            IReadOnlyList<(SwiftPattern Pattern, SwiftExpr? Where)> labels = [];
            if (TakeWord("case")) labels = Inside(Labels, isAPattern: true);
            else NeedWord("default");
            Need(":");

            var start = Now;
            var statements = Statements(() => IsWord("case") || IsWord("default") || IsSign("}") || IsAWaysEnd() || IsSign("@") && IsWord(Ahead(), "unknown") || IsDirective("#if") && HoldsCases());
            if (statements.Count == 0 && !IsAWaysEnd() && Now.Kind != SwiftTokenKind.End && !ends() && !IsWord("case") && !IsWord("default")) throw Unexpected("a statement");
            cases.Add(new SwiftCase(SpanFrom(first), labels, new SwiftBlock(statements.Count == 0 ? SpanOf(start) : SpanFrom(start), statements)));
        }

        return cases;
    }

    /// <summary>Whether the #if here has a switch's cases in it, and not more of the case before it.</summary>
    private bool HoldsCases()
    {
        var at = _at + 1;
        while (at < _tokens.Count - 1 && !_tokens[at].OnNewLine) at++;
        return IsWord(_tokens[at], "case") || IsWord(_tokens[at], "default") || IsSign(_tokens[at], "@");
    }

    private List<(SwiftPattern Pattern, SwiftExpr? Where)> Labels()
    {
        var labels = new List<(SwiftPattern Pattern, SwiftExpr? Where)>();
        do labels.Add((Pattern(), TakeWord("where") ? Inside(Expression, _stopsAtABrace, isAPattern: false) : null));
        while (TakeSign(","));
        return labels;
    }

    private List<SwiftCondition> Conditions() => Inside(() =>
    {
        var conditions = new List<SwiftCondition>();
        do
        {
            // A comma after the last one is let stand, since Swift 6.1.
            if (conditions.Count > 0 && IsSign("{")) break;

            var first = Now;
            if (IsSign("#available") || IsSign("#unavailable") || IsSign("#_hasSymbol"))
            {
                _at = PastTheBracketAt(_at + 1);
                conditions.Add(new SwiftCondition(SpanFrom(first), null, null, false));
            }
            else if (TakeWord("case"))
            {
                var fits = Inside(Pattern, stopsAtABrace: true, isAPattern: true);
                Need("=");
                var value = Expression();
                conditions.Add(new SwiftCondition(SpanFrom(first), fits, value, false));
            }
            else if (IsWord("let") || IsWord("var"))
            {
                var changes = Take().Text == "var";
                var name = NamingPattern(changes);
                var opened = TakeSign("=") ? Expression() : null;
                conditions.Add(new SwiftCondition(SpanFrom(first), name, opened, true));
            }
            else
            {
                var asked = Expression();
                conditions.Add(new SwiftCondition(SpanFrom(first), null, asked, false));
            }
        }
        while (TakeSign(","));

        return conditions;
    }, stopsAtABrace: true, isAPattern: false);

    private SwiftFor For()
    {
        var first = Take();
        while (TakeWord("try") || TakeWord("await") || IsWord("unsafe") && Ahead().Kind == SwiftTokenKind.Name && !IsWord(Ahead(), "in") && TakeWord("unsafe"))
        {
        }

        var isCase = TakeWord("case");
        SwiftPattern item;
        if (isCase) item = Inside(Pattern, isAPattern: true);
        else item = NamingPattern(changes: !TakeWord("let") && TakeWord("var"));

        NeedWord("in");
        var items = Inside(Expression, stopsAtABrace: true, isAPattern: false);
        var where = TakeWord("where") ? Inside(Expression, stopsAtABrace: true, isAPattern: false) : null;
        var body = Block();
        return new SwiftFor(SpanFrom(first), item, isCase, items, where, body);
    }

    // ---- #if ----

    private bool IsAWaysEnd() => IsDirective("#elseif") || IsDirective("#else") || IsDirective("#endif");

    private SwiftNode Directive(Func<List<SwiftNode>> read)
    {
        var first = Now;
        if (IsDirective("#if"))
        {
            var (chosen, leftOut) = Ways(read);
            return new SwiftWays(SpanFrom(first), chosen, leftOut);
        }

        _at++;
        if (IsSign("(")) _at = PastTheBracketAt(_at);
        return new SwiftOther(SpanFrom(first), first.Text, "");
    }

    /// <summary>What the way of an #if holds that this computer builds, and what the others hold.</summary>
    private (List<T> Read, List<T> LeftOut) Ways<T>(Func<List<T>> read)
    {
        var (chosen, leftOut, found) = (new List<T>(), new List<T>(), false);
        while (true)
        {
            var directive = Take();
            if (directive.Text == "#endif") return (chosen, leftOut);
            if (directive.Text is not ("#if" or "#elseif" or "#else")) throw new CannotRead(directive.Line, "the #if here is never closed");

            var start = _at;
            while (Now.Kind != SwiftTokenKind.End && !Now.OnNewLine) _at++;
            var holds = !found && (directive.Text == "#else" || SwiftWaysAsked.Holds(_tokens, start, _at));
            (holds ? chosen : leftOut).AddRange(read());
            found |= holds;
            if (!IsAWaysEnd()) throw new CannotRead(directive.Line, "the #if here is never closed");
        }
    }

    // ---- Patterns ----

    /// <summary>A name or names being made: total, (name, age), _, and the type after a colon.</summary>
    private SwiftPattern NamingPattern(bool changes)
    {
        var pattern = NamingPart(changes);
        if (!IsSign(":")) return pattern;

        _at++;
        var type = Type();
        return new SwiftTyped(SpanFrom(pattern.Span), pattern, type);
    }

    private SwiftPattern NamingPart(bool changes)
    {
        var first = Now;
        if (TakeSign("("))
        {
            var items = new List<(string? Label, SwiftPattern Part)>();
            while (!IsSign(")"))
            {
                var label = IsName(Now) && IsSign(Ahead(), ":") ? Take().Text : null;
                if (label is not null) _at++;
                items.Add((label, NamingPattern(changes)));
                if (!TakeSign(",")) break;
            }

            Need(")");
            return items is [(null, var only)] ? only : new SwiftParts(SpanFrom(first), items);
        }

        if (TakeWord("_")) return new SwiftAnything(SpanOf(first));
        if (IsWord("self") && IsSign(Ahead(), "=") || IsWord("self") && !_isAPattern) return new SwiftNamed(SpanOf(Take()), "self", changes);
        return new SwiftNamed(SpanOf(NeedName()), first.Text, changes);
    }

    /// <summary>A pattern a value has to fit. Swift reads it as it reads a value, in which let n and is Dog may stand as well.</summary>
    private SwiftPattern Pattern()
    {
        var read = Expression();
        return AsAPattern(read, null);
    }

    /// <param name="naming">Whether names in it are new ones, as they are after let and var, and whether those can be given other values.</param>
    private static SwiftPattern AsAPattern(SwiftExpr read, bool? naming)
    {
        var span = read.Span;
        switch (read)
        {
            case SwiftPatternValue value: return value.Pattern;
            case SwiftName { Name: "_" }: return new SwiftAnything(span);
            case SwiftName name when naming is { } changes: return new SwiftNamed(span, name.Name, changes);
            case SwiftTuple { Items: [{ Label: null, Value: var only }] }: return AsAPattern(only, naming);
            case SwiftTuple several: return new SwiftParts(span, [.. several.Items.Select(item => (item.Label, AsAPattern(item.Value, naming)))]);
            case SwiftImplicit implied: return new SwiftCasePattern(span, null, implied.Name, null);
            case SwiftMaybe there: return new SwiftThere(span, AsAPattern(there.Operand, naming));
            case SwiftCast { How: "as" } cast: return new SwiftOfType(span, AsAPattern(cast.Value, naming), cast.Type);
            case SwiftDot { Target: SwiftName { Name: [>= 'A' and <= 'Z', ..] type }, Name: not "self" } dot: return new SwiftCasePattern(span, type, dot.Name, null);

            case SwiftCall { Callee: SwiftImplicit implied } call:
                return new SwiftCasePattern(span, null, implied.Name, [.. call.Arguments.Select(argument => (argument.Label, AsAPattern(argument.Value, naming)))]);

            case SwiftCall { Callee: SwiftDot { Target: SwiftName { Name: [>= 'A' and <= 'Z', ..] type } } dot } call:
                return new SwiftCasePattern(span, type, dot.Name, [.. call.Arguments.Select(argument => (argument.Label, AsAPattern(argument.Value, naming)))]);

            default: return new SwiftSame(span, read);
        }
    }

    // ---- Types ----

    private static SwiftType Plain(SourceSpan span, string name, params SwiftType[] arguments) => new(span, name, arguments, false, name);

    private SwiftType Type() => Nested(() =>
    {
        var (first, from) = (Now, _at);
        var isInOut = false;
        while (true)
        {
            if (IsSign("@")) Attribute();
            else if (TakeWord("inout")) isInOut = true;
            else if ((IsWord("some") || IsWord("any") || IsWord("each") || IsWord("repeat") || IsWord("borrowing") || IsWord("consuming") || IsWord("sending") || IsWord("isolated") || IsWord("__owned") || IsWord("__shared") || IsWord("_const") || IsWord("nonisolated")) &&
                     (Ahead().Kind == SwiftTokenKind.Name && !IsWord(Ahead(), "in") || IsSign(Ahead(), "(") || IsSign(Ahead(), "[") || IsSign(Ahead(), "~") || IsSign(Ahead(), "@"))) _at++;
            else break;
        }

        var type = TypeWithoutWords();

        // Shape & Named is either's name at once: the first is the one it goes by here.
        while (IsSign("&"))
        {
            _at++;
            TypeWithoutWords();
        }

        if (IsSign("->") || IsWord("throws") || IsWord("rethrows") || IsWord("async") && (IsSign(Ahead(), "->") || IsWord(Ahead(), "throws")))
        {
            TakeWord("async");
            if ((TakeWord("throws") || TakeWord("rethrows")) && IsSign("(")) _at = PastTheBracketAt(_at);
            Need("->");
            var gives = Type();
            IReadOnlyList<SwiftType> given = type is { Name: SwiftType.Tuple, Optional: false } ? type.Arguments : [type];
            type = new SwiftType(SpanFrom(first), SwiftType.Function, [.. given, gives], false, "");
        }

        return type with { IsInOut = isInOut, Written = Written(from, _at), Span = SpanFrom(first), MayBeAnything = type.MayBeAnything || _mayBeAnything.Contains(type.Name) };
    });

    private SwiftType TypeName() => TypeWithoutWords();

    private SwiftType TypeWithoutWords()
    {
        var (first, from) = (Now, _at);
        SwiftType type;
        if (TakeSign("["))
        {
            // [3 of Int], an array whose length is part of its type.
            if ((Now.Kind == SwiftTokenKind.Whole || IsName(Now)) && IsWord(Ahead(), "of")) _at += 2;
            var item = Type();
            type = TakeSign(":") ? Plain(SpanOf(first), "Dictionary", item, Type()) : Plain(SpanOf(first), "Array", item);
            Need("]");
        }
        else if (TakeSign("("))
        {
            var parts = new List<SwiftType>();
            var labels = new List<string?>();
            while (!IsSign(")"))
            {
                string? label = null;
                if (Now.Kind == SwiftTokenKind.Name && IsSign(Ahead(), ":")) (label, _at) = (Now.Text, _at + 2);
                else if (Now.Kind == SwiftTokenKind.Name && Ahead().Kind == SwiftTokenKind.Name && IsSign(Ahead(2), ":")) (label, _at) = (Now.Text == "_" ? Ahead().Text : Now.Text, _at + 3);
                labels.Add(label);
                var part = Type();
                TakeSign("...");
                parts.Add(part);
                if (!TakeSign(",")) break;
            }

            Need(")");
            type = parts is [var only] && labels[0] is null && !IsSign("->") && !IsWord("throws") && !IsWord("async") && !IsWord("rethrows") ? only : new SwiftType(SpanOf(first), SwiftType.Tuple, parts, false, "") { Labels = labels };
        }
        else if (IsSign("~"))
        {
            _at++;
            return TypeWithoutWords();
        }
        else
        {
            var name = Now.Kind == SwiftTokenKind.Name ? Take().Text : throw Unexpected("a type");
            if (!Before.IsQuoted && Kept.Contains(name) && name is not ("Any" or "Self" or "self" or "class")) throw new CannotRead(Before.Line, $"Axiom expected a type and met '{name}'");
            var arguments = StartsWithSign('<') ? TypeArguments() : [];
            // NIOSSL::Certificate is the type of that module, whatever else goes by the name here.
            while ((IsSign(".") || IsSign("::")) && Ahead().Kind == SwiftTokenKind.Name)
            {
                _at++;
                var word = Take().Text;
                if (word is "Type" or "Protocol")
                {
                    arguments = [Plain(SpanOf(first), name, [.. arguments])];
                    name = "Type";
                    continue;
                }

                name = word;
                arguments = StartsWithSign('<') ? TypeArguments() : [];
            }

            type = Plain(SpanOf(first), name, [.. arguments]);
            if (name == "Optional" && arguments is [var held]) type = held with { Optional = true, MayBeAnything = held.MayBeAnything || held.Optional };
        }

        while (Now.LeftBound && (StartsWithSign('?') || StartsWithSign('!')))
        {
            var opens = StartsWithSign('!');
            TakeFirstOf(opens ? '!' : '?');
            type = type with { Optional = true, OpensItself = opens, MayBeAnything = type.MayBeAnything || type.Optional };
        }

        return type with { Written = Written(from, _at), Span = SpanFrom(first), MayBeAnything = type.MayBeAnything || _mayBeAnything.Contains(type.Name) };
    }

    private List<SwiftType> TypeArguments()
    {
        TakeFirstOf('<');
        var types = new List<SwiftType>();
        while (!StartsWithSign('>'))
        {
            if (Now.Kind == SwiftTokenKind.Whole) types.Add(Plain(SpanOf(Now), Take().Text));
            else types.Add(Type());
            if (!TakeSign(",")) break;
        }

        TakeFirstOf('>');
        return types;
    }

    /// <summary>The names between &lt; and &gt; after what is declared, each of which stands for a type, maybe one with nil in it.</summary>
    private List<string> StandsFor()
    {
        var names = new List<string>();
        if (!StartsWithSign('<')) return names;

        TakeFirstOf('<');
        while (!StartsWithSign('>'))
        {
            while (IsSign("@")) Attribute();
            if (IsWord("each") || IsWord("let")) _at++;
            names.Add(NeedName().Text);
            if (TakeSign(":")) Type();
            if (!TakeSign(",")) break;
        }

        if (IsWord("where")) Where();
        TakeFirstOf('>');
        foreach (var name in names) _mayBeAnything.Add(name);
        return names;
    }

    /// <summary>where T: Equatable, Key == String - which says what a type has to be, and nothing of what the program does.</summary>
    private bool Where()
    {
        if (!TakeWord("where")) return false;
        do
        {
            while (IsSign("@")) Attribute();
            Type();
            if (!TakeSign(":") && !TakeSign("==")) throw Unexpected("':'");
            if (Now.Kind == SwiftTokenKind.Whole) _at++;
            else Type();
        }
        while (TakeSign(","));
        return true;
    }

    /// <summary>@name, @name(...) and @Module.name, by its name.</summary>
    private string Attribute()
    {
        Need("@");
        var name = Take().Text;
        while (IsSign(".") && Ahead().Kind == SwiftTokenKind.Name)
        {
            _at++;
            name = Take().Text;
        }

        if (StartsWithSign('<')) TypeArguments();
        if (IsSign("(") && Now.LeftBound) _at = PastTheBracketAt(_at);
        return name;
    }
}
