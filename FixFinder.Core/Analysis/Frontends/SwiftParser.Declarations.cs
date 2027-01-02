using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Frontends;

internal sealed partial class SwiftParser
{
    /// <summary>Whether a declaration starts here. Most of the words before one can be names too: open = true is no declaration.</summary>
    private bool StartsADeclaration(int at, bool isAMember)
    {
        while (at < _tokens.Count - 1)
        {
            var token = _tokens[at];
            if (IsSign(token, "@"))
            {
                at += 2;
                while (IsSign(_tokens[at], ".") && _tokens[at + 1].Kind == SwiftTokenKind.Name) at += 2;
                if (IsSign(_tokens[at], "(") && _tokens[at].LeftBound) at = PastTheBracketAt(at);
                if (_tokens[at].Kind != SwiftTokenKind.Name && !IsSign(_tokens[at], "@")) return false;
                continue;
            }

            if (token.Kind != SwiftTokenKind.Name || token.IsQuoted) return false;
            if (WordsThatDeclare.Contains(token.Text))
            {
                // A word before it has been met, or this is the member of a type: init(name:) and subscript(at:) stand nowhere else.
                return token.Text is not ("init" or "subscript" or "deinit") || isAMember;
            }

            if (token.Text == "case") return isAMember;
            if (token.Text is "actor" or "macro" && _tokens[at + 1] is { Kind: SwiftTokenKind.Name, OnNewLine: false } next && IsName(next)) return true;
            if (!WordsBeforeADeclaration.Contains(token.Text)) return false;

            at++;
            if (IsSign(_tokens[at], "(")) at = PastTheBracketAt(at);
        }

        return false;
    }

    private List<SwiftDeclaration> Members()
    {
        Need("{");
        var members = Inside(() => Members(() => IsSign("}")), isAPattern: false);
        Need("}");
        return members;
    }

    private List<SwiftDeclaration> Members(Func<bool> ends)
    {
        var members = new List<SwiftDeclaration>();
        while (!ends())
        {
            if (TakeSign(";")) continue;
            if (Now.Kind == SwiftTokenKind.Directive)
            {
                if (Directive(() => HoldsOnlyAttributes() ? [] : [.. Members(IsAWaysEnd)]) is SwiftWays ways) members.AddRange(ways.Read.OfType<SwiftDeclaration>());
                continue;
            }

            if (Now.Kind == SwiftTokenKind.Sign && Now.Text[0] == '#')
            {
                var made = Expression();
                members.Add(new SwiftOther(made.Span, "a macro", Now.Text));
                continue;
            }

            if (!StartsADeclaration(_at, isAMember: true)) throw Unexpected("a declaration");
            members.Add(Declaration(isAMember: true));
        }

        return members;
    }

    /// <summary>Takes the attributes an #if holds by themselves, for the declaration after it: #if compiler(>=6) @inlinable #endif.</summary>
    private bool HoldsOnlyAttributes()
    {
        var before = _at;
        while (IsSign("@")) Attribute();
        if (_at > before && IsAWaysEnd()) return true;
        _at = before;
        return false;
    }

    private SwiftDeclaration Declaration(bool isAMember) => Nested(() =>
    {
        var first = Now;
        var attributes = new List<string>();
        var words = new List<string>();
        while (true)
        {
            if (IsSign("@")) attributes.Add(Attribute());
            else if (WordsBeforeADeclaration.Contains(Now.Text) && !(IsWord("class") && !IsAWordBefore())) words.Add(WordBefore());
            else break;
        }

        // What is made says where it starts by its own word, as Swift has it: the span does not hold the words before it.
        var start = Now;
        var declaration = Declared(start, words);
        return declaration with { Words = words, Attributes = attributes };
    });

    /// <summary>Whether class here is a word before another: class func make(), and not class Shop.</summary>
    private bool IsAWordBefore() => Ahead() is { Kind: SwiftTokenKind.Name, IsQuoted: false } next && (WordsThatDeclare.Contains(next.Text) || WordsBeforeADeclaration.Contains(next.Text) && StartsADeclaration(_at + 1, isAMember: true));

    private string WordBefore()
    {
        var word = Take().Text;
        if (!IsSign("(")) return word;

        var from = _at;
        _at = PastTheBracketAt(_at);
        return word + Written(from, _at);
    }

    private SwiftDeclaration Declared(SwiftToken start, List<string> words)
    {
        switch (start.Text)
        {
            case "let" or "var":
                return Variables();

            case "func":
                _at++;
                return Function(start, FunctionName());

            case "init":
                _at++;
                var mayGiveNil = Now.LeftBound && (TakeSign("?") || TakeSign("!"));
                return Function(start, start with { Text = SwiftFunction.Maker }) with { MayGiveNil = mayGiveNil && Before.Text != "!" };

            case "deinit":
                _at++;
                while (TakeWord("async"))
                {
                }

                var runs = IsSign("{") ? Block() : null;
                return new SwiftFunction(SpanFrom(start), SwiftFunction.Unmaker, SpanOf(start), [], null, runs);

            case "subscript":
                return Subscript();

            case "struct" or "class" or "enum" or "protocol" or "actor" or "extension":
                return TypeDeclaration();

            case "case":
                return CasesMade();

            case "import":
                return Import();

            case "typealias" or "associatedtype":
                _at++;
                var name = NeedName();
                if (StartsWithSign('<')) StandsFor();
                if (TakeSign(":"))
                {
                    do Type();
                    while (TakeSign(","));
                }

                var stands = TakeSign("=") ? Type() : null;
                Where();
                if (start.Text == "associatedtype" || stands is { Optional: true } or { MayBeAnything: true }) _mayBeAnything.Add(name.Text);
                return new SwiftTypeName(SpanFrom(start), name.Text, stands, start.Text == "associatedtype");

            case "operator":
                _at++;
                var sign = Take().Text;
                if (TakeSign(":"))
                {
                    do _at++;
                    while (TakeSign(","));
                }

                if (IsSign("{")) _at = PastTheBracketAt(_at);
                return new SwiftOther(SpanFrom(start), "operator", sign);

            case "precedencegroup":
                _at++;
                var group = NeedName().Text;
                _at = PastTheBracketAt(_at);
                return new SwiftOther(SpanFrom(start), "precedencegroup", group);

            case "macro":
                _at++;
                var macro = NeedName().Text;
                StandsFor();
                if (IsSign("(")) _at = PastTheBracketAt(_at);
                if (TakeSign("->")) Type();
                if (TakeSign("=")) Expression();
                Where();
                return new SwiftOther(SpanFrom(start), "macro", macro);

            default:
                throw Unexpected("a declaration");
        }
    }

    private SwiftImport Import()
    {
        var first = Take();
        if (Now.Text is "struct" or "class" or "enum" or "protocol" or "func" or "var" or "let" or "typealias") _at++;
        var module = NeedName().Text;
        while (TakeSign(".")) Take();
        return new SwiftImport(SpanFrom(first), module);
    }

    // ---- Variables ----

    private SwiftVariables Variables()
    {
        var first = Take();
        var changes = first.Text == "var";
        var made = new List<SwiftVariable>();
        do
        {
            var start = Now;
            var pattern = NamingPattern(changes);
            var value = TakeSign("=") ? Inside(Expression, stopsAtABrace: false, isAPattern: false) : null;
            SwiftBlock? get = null;
            IReadOnlyList<SwiftAccessor> watchers = [];
            var isOnlyAsked = false;
            if (IsSign("{") && !(value is not null && !StartsAccessors()))
            {
                if (StartsAccessors())
                {
                    var accessors = Accessors();
                    get = accessors.FirstOrDefault(accessor => accessor.Word is "get" or "_read" or "unsafeAddress" or "borrow")?.Body;
                    watchers = [.. accessors.Where(accessor => accessor.Word is not ("get" or "_read" or "unsafeAddress" or "borrow"))];
                    isOnlyAsked = get is null && accessors.Any(accessor => accessor.Word == "get");
                }
                else get = Inside(Block);
            }

            made.Add(new SwiftVariable(SpanFrom(start), pattern, value, get, watchers) { IsOnlyAsked = isOnlyAsked });
        }
        while (TakeSign(","));

        return new SwiftVariables(SpanFrom(first), changes, made);
    }

    /// <summary>Whether the { here holds what is run as a variable is read or given a value: { get ... }, { didSet ... }.</summary>
    private bool StartsAccessors()
    {
        if (!IsSign("{")) return false;
        var at = _at + 1;
        while (IsSign(_tokens[at], "@"))
        {
            at += 2;
            if (IsSign(_tokens[at], "(") && _tokens[at].LeftBound) at = PastTheBracketAt(at);
        }

        while (at < _tokens.Count - 1 && _tokens[at].Text is "mutating" or "nonmutating" or "__consuming" or "consuming" or "borrowing" or "private" or "fileprivate" or "internal") at++;
        return _tokens[at] is { Kind: SwiftTokenKind.Name, IsQuoted: false, Text: "get" or "set" or "willSet" or "didSet" or "_read" or "_modify" or "borrow" or "mutate" or "unsafeAddress" or "unsafeMutableAddress" } &&
               at + 1 < _tokens.Count && (IsSign(_tokens[at + 1], "{") || IsSign(_tokens[at + 1], "}") || IsSign(_tokens[at + 1], "(") || _tokens[at + 1].Text is "get" or "set" or "async" or "throws" or "nonmutating" or "mutating");
    }

    private List<SwiftAccessor> Accessors()
    {
        Need("{");
        var accessors = new List<SwiftAccessor>();
        while (!IsSign("}"))
        {
            var first = Now;
            while (IsSign("@")) Attribute();
            while (Now.Text is "mutating" or "nonmutating" or "__consuming" or "consuming" or "borrowing" or "private" or "fileprivate" or "internal") _at++;
            var word = NeedName().Text;
            string? parameter = null;
            if (TakeSign("("))
            {
                parameter = NeedName().Text;
                Need(")");
            }

            while (TakeWord("async") || TakeWord("throws"))
                if (IsSign("(")) _at = PastTheBracketAt(_at);
            var body = IsSign("{") ? Inside(Block) : null;
            accessors.Add(new SwiftAccessor(SpanFrom(first), word, parameter, body));
        }

        Need("}");
        return accessors;
    }

    // ---- Functions ----

    private SwiftToken FunctionName()
    {
        // static func == (a: Self, b: Self), and func ==<T>(a: T, b: T), whose < is not a part of its name.
        var name = Take();
        if (name.Kind != SwiftTokenKind.Sign || name.Text.Length < 2 || !name.Text.EndsWith('<') || Now.Kind != SwiftTokenKind.Name) return name;

        _at--;
        _tokens[_at] = name with { Text = "<", Column = name.EndColumn - 1 };
        return name with { Text = name.Text[..^1], EndColumn = name.EndColumn - 1 };
    }

    private SwiftFunction Function(SwiftToken start, SwiftToken name)
    {
        StandsFor();

        // A sign stands between its two values, which are handed to it with no labels.
        var parameters = name.Kind == SwiftTokenKind.Sign ? [.. Parameters().Select(parameter => parameter with { Label = null })] : Parameters();
        var isAsync = TakeWord("async") || TakeWord("reasync");
        var throws = TakeWord("throws") || TakeWord("rethrows");
        if (throws && IsSign("(")) _at = PastTheBracketAt(_at);
        var gives = TakeSign("->") ? Type() : null;
        Where();
        var body = IsSign("{") ? Inside(Block) : null;
        return new SwiftFunction(SpanFrom(start), name.Text, SpanOf(name), parameters, gives, body) { Throws = throws, IsAsync = isAsync };
    }

    private SwiftFunction Subscript()
    {
        var first = Take();
        StandsFor();

        // subscript(at place: Int) names its value for the caller only where it is given a name of its own.
        var parameters = Parameters().Select(parameter => parameter.Label == parameter.Name ? parameter with { Label = null } : parameter).ToList();
        Need("->");
        var gives = Type();
        Where();
        SwiftBlock? body = null;
        IReadOnlyList<SwiftAccessor> watchers = [];
        if (StartsAccessors())
        {
            var accessors = Accessors();
            body = accessors.FirstOrDefault(accessor => accessor.Word is "get" or "_read" or "unsafeAddress")?.Body;
            watchers = [.. accessors.Where(accessor => accessor.Word is not ("get" or "_read" or "unsafeAddress"))];
        }
        else if (IsSign("{")) body = Inside(Block);

        return new SwiftFunction(SpanFrom(first), SwiftFunction.Subscript, SpanOf(first), parameters, gives, body) { Watchers = watchers };
    }

    private List<SwiftParameter> Parameters() => Inside(() =>
    {
        Need("(");
        var parameters = new List<SwiftParameter>();
        while (!IsSign(")"))
        {
            var first = Now;
            var start = _at;
            while (IsSign("@")) Attribute();
            var label = Now;
            if (label.Kind == SwiftTokenKind.Name) _at++;
            var name = Now.Kind == SwiftTokenKind.Name ? Take() : label;

            // What an enum's case holds may be a type alone: case square(Double), case either([Int]).
            if (label.Kind != SwiftTokenKind.Name || !TakeSign(":"))
            {
                _at = start;
                var only = Type();
                parameters.Add(new SwiftParameter(SpanFrom(first), null, "", only, TakeSign("=") ? Expression() : null, false));
                if (!TakeSign(",")) break;
                continue;
            }

            var type = Type();
            var takesMany = TakeSign("...");
            var usual = TakeSign("=") ? Expression() : null;
            parameters.Add(new SwiftParameter(SpanFrom(first), label.Text == "_" ? null : label.Text, name.Text, type, usual, takesMany));
            if (!TakeSign(",")) break;
        }

        Need(")");
        return parameters;
    }, stopsAtABrace: false, isAPattern: false);

    // ---- Types ----

    private SwiftTypeDeclaration TypeDeclaration()
    {
        var first = Take();
        var kind = first.Text switch { "struct" => SwiftKind.Struct, "class" => SwiftKind.Class, "enum" => SwiftKind.Enum, "protocol" => SwiftKind.Protocol, "actor" => SwiftKind.Actor, _ => SwiftKind.Extension };
        SwiftToken name;
        List<string> stands = [];
        if (kind == SwiftKind.Extension)
        {
            name = Now;
            var added = Type();
            name = name with { Kind = SwiftTokenKind.Name, Text = added.Name };
        }
        else
        {
            name = NeedName();
            if (kind == SwiftKind.Protocol && StartsWithSign('<')) TypeArguments();
            else stands = StandsFor();
        }

        var above = new List<SwiftType>();
        if (TakeSign(":"))
        {
            do above.Add(Type());
            while (TakeSign(","));
        }

        var isForSome = Where();
        var members = Members();
        return new SwiftTypeDeclaration(SpanFrom(first), kind, name.Text, SpanOf(name), above, members) { Stands = stands, IsForSome = isForSome };
    }

    private SwiftCases CasesMade()
    {
        var first = Take();
        var made = new List<SwiftCaseMade>();
        do
        {
            var name = Now.Kind == SwiftTokenKind.Name ? Take() : throw Unexpected("a name");
            var holds = IsSign("(") ? Parameters() : [];
            var raw = TakeSign("=") ? Inside(Expression, isAPattern: false) : null;
            made.Add(new SwiftCaseMade(SpanFrom(name), name.Text, holds, raw));
        }
        while (TakeSign(","));

        return new SwiftCases(SpanFrom(first), made);
    }
}
