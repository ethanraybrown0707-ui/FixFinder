using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Frontends;

/// <summary>A type as C writes it: a name, how many stars follow it, and the sizes of any array brackets.</summary>
internal sealed record CType(string Name, int Pointers, IReadOnlyList<Expr?> Dimensions)
{
    public static CType Unknown { get; } = new("?", 0, []);

    public bool IsPointer => Pointers > 0;

    public IrType Ir =>
        Dimensions.Count > 0 ? IrType.Named("array", IrType.Named(Name))
        : Pointers > 0 ? IrType.Named(Name + new string('*', Pointers))
        : IrType.Named(Name);
}

/// <summary>
/// FixFinder's own C and C++ reader: tokens in, IR out. It reads the shapes ordinary programs are written in -
/// functions, structs, classes, pointers, arrays, loops - and keeps anything it cannot represent exactly, such as a
/// template or an operator overload, as something unknown rather than guessing. A pointer's star is a member read
/// called <c>*</c>, so going through a null pointer is found the same way as reading a field of nothing.
/// </summary>
internal sealed class CParser(string file, IReadOnlyList<CToken> tokens, bool cpp)
{
    private static readonly HashSet<string> TypeWords = new(StringComparer.Ordinal)
    {
        "void", "char", "short", "int", "long", "float", "double", "signed", "unsigned", "_Bool", "bool", "struct", "union", "enum",
        "const", "volatile", "static", "extern", "register", "inline", "restrict", "auto", "_Atomic", "_Thread_local", "constexpr",
        "virtual", "explicit", "mutable", "friend", "typename", "decltype", "noexcept",
    };

    private static readonly HashSet<string> Ignored = new(StringComparer.Ordinal)
    {
        "const", "volatile", "static", "extern", "register", "inline", "restrict", "_Atomic", "_Thread_local", "constexpr",
        "virtual", "explicit", "mutable", "friend", "noexcept", "override", "final",
    };

    private readonly List<IrFunction> _functions = [];
    private readonly List<IrClass> _classes = [];
    private readonly HashSet<string> _typedefs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<IrField>> _structs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _constants = new(StringComparer.Ordinal);
    private readonly List<Dictionary<string, CType>> _scopes = [];

    /// <summary>For each scope, the name each variable declared in it has in the IR - its own, or one with a ' after it.</summary>
    private readonly List<Dictionary<string, string>> _irNames = [];
    private readonly List<string?> _breaks = [];
    private readonly HashSet<string> _taken = new(StringComparer.Ordinal);
    private string? _owner;
    private bool _hasGoto;

    /// <summary>The function being read, which a lambda written inside it is enclosed by.</summary>
    private string? _function;

    /// <summary>The names given to lambdas so far: two written on one line are told apart.</summary>
    private readonly HashSet<string> _named = new(StringComparer.Ordinal);
    private int _at;
    private int _depth;
    private int _steps;

    public string? Problem { get; private set; }

    public (IReadOnlyList<IrFunction> Functions, IReadOnlyList<IrClass> Classes) Parse()
    {
        EnterScope();

        while (!AtEnd && Reading())
        {
            var before = _at;
            Declaration(owner: null);
            if (_at == before) _at++;
        }

        foreach (var (name, fields) in _structs)
        {
            if (_classes.Any(c => c.Name == name)) continue;
            _classes.Add(new IrClass(SourceSpan.None, name, [], fields, []));
        }

        return (_functions, _classes);
    }

    // ---- Tokens ----

    private bool AtEnd => Current.Kind == CTokenKind.End;

    private CToken Current => tokens[Math.Min(_at, tokens.Count - 1)];

    private CToken? At(int ahead) => _at + ahead < tokens.Count ? tokens[_at + ahead] : null;

    private CToken Take() => tokens[Math.Min(_at++, tokens.Count - 1)];

    /// <summary>
    /// One more piece read. A reader written by hand meets every shape real code is written in, including ones it was
    /// not taught; rather than go round for ever, it gives up on the file and says so.
    /// </summary>
    private bool Reading()
    {
        if (Problem is not null) return false;
        if (++_steps <= 4_000_000) return true;

        Problem = $"line {Current.Line}: Axiom could not read this file";
        return false;
    }

    private bool Is(string text) => Current.Text == text && Current.Kind is CTokenKind.Punctuator or CTokenKind.Keyword;

    private bool IsAhead(int ahead, string text) => At(ahead) is { } token && token.Text == text && token.Kind is CTokenKind.Punctuator or CTokenKind.Keyword;

    private bool Eat(string text)
    {
        if (!Is(text)) return false;
        _at++;
        return true;
    }

    private void Expect(string text)
    {
        if (Eat(text)) return;
        Problem ??= $"line {Current.Line}: expected {text} but found {(AtEnd ? "the end of the file" : Current.Text)}";
        if (!AtEnd) _at++;
    }

    private SourceSpan Span(CToken token) => new(file, token.Line, token.Column, token.EndLine, token.EndColumn);

    /// <summary>From a token to the last one read.</summary>
    /// <remarks>
    /// Clamped at both ends, the way <see cref="Current"/> and <see cref="Take"/> are. Take lets the position run past
    /// the end of the tokens on purpose, so a program that stops half way through a declaration is read to its end
    /// rather than refused - and this was the one read that forgot it, which made exactly those programs throw.
    /// </remarks>
    private SourceSpan From(CToken start)
    {
        var last = tokens[Math.Clamp(_at - 1, 0, tokens.Count - 1)];
        return new SourceSpan(file, start.Line, start.Column, last.EndLine, last.EndColumn);
    }

    /// <summary>
    /// Skips past the next <paramref name="text"/> that is not inside brackets opened on the way. A closing bracket that
    /// was never opened ends the skip without being taken - unless it is what was asked for, as the ) that ends a catch's
    /// declaration is.
    /// </summary>
    private void SkipTo(string text)
    {
        var depth = 0;
        while (!AtEnd)
        {
            if (depth == 0 && Is(text))
            {
                _at++;
                return;
            }

            if (Is("{") || Is("(") || Is("[")) depth++;
            else if (Is("}") || Is(")") || Is("]")) depth--;

            if (depth < 0) return;
            _at++;
        }
    }

    private void SkipBlock()
    {
        if (!Is("{")) return;

        var depth = 0;
        while (!AtEnd)
        {
            if (Is("{")) depth++;
            else if (Is("}"))
            {
                depth--;
                _at++;
                if (depth == 0) return;
                continue;
            }

            _at++;
        }
    }

    // ---- Names ----

    /// <summary>Gives a name declared again inside a block a name of its own, so the outer one keeps its value.</summary>
    private string Declare(string name, CType type)
    {
        if (_scopes[^1].ContainsKey(name)) return _irNames[^1].GetValueOrDefault(name, name);

        var ir = name;
        while (!_taken.Add(ir)) ir += "'";

        _scopes[^1][name] = type;
        if (ir != name) _scopes[^1][ir] = type;
        _irNames[^1][name] = ir;
        return ir;
    }

    /// <summary>
    /// The variable a name used in the code stands for: the one declared in the nearest scope, under the name it was
    /// given there - a name declared again inside a block is a different variable from the one outside it.
    /// </summary>
    private string Resolve(string name)
    {
        for (var i = _irNames.Count - 1; i >= 0; i--)
            if (_irNames[i].TryGetValue(name, out var ir)) return ir;
        return name;
    }

    private void EnterScope()
    {
        _scopes.Add(new Dictionary<string, CType>(StringComparer.Ordinal));
        _irNames.Add(new Dictionary<string, string>(StringComparer.Ordinal));
    }

    private void LeaveScope()
    {
        _scopes.RemoveAt(_scopes.Count - 1);
        _irNames.RemoveAt(_irNames.Count - 1);
    }

    private CType? Known(string name)
    {
        for (var i = _scopes.Count - 1; i >= 0; i--)
            if (_scopes[i].TryGetValue(name, out var type)) return type;
        return null;
    }

    private List<Stmt> InScope(Func<List<Stmt>> read)
    {
        EnterScope();
        try
        {
            return read();
        }
        finally
        {
            LeaveScope();
        }
    }

    // ---- Declarations ----

    /// <summary>The declarations inside a namespace's or an extern "C" block's braces, up to the closing one.</summary>
    private void DeclarationsInsideBraces(string? owner)
    {
        while (!Is("}") && !AtEnd && Reading())
        {
            var before = _at;
            Declaration(owner);

            // A ) or ] that no declaration starts with is stepped over, as at the top of the file: without this, a
            // namespace holding one went round for ever, and the check of that program never finished.
            if (_at == before) _at++;
        }

        Expect("}");
    }

    private void Declaration(string? owner)
    {
        if (Eat(";")) return;

        var start = Current;

        if (Is("template"))
        {
            _at++;
            SkipAngles();
            return;
        }

        if (Is("namespace"))
        {
            _at++;
            while (!Is("{") && !AtEnd) _at++;
            if (Eat("{")) DeclarationsInsideBraces(owner);

            return;
        }

        if (Is("using") || Is("public") || Is("private") || Is("protected"))
        {
            if (Is("public") || Is("private") || Is("protected"))
            {
                if (IsAhead(1, ":"))
                {
                    _at += 2;
                    return;
                }
            }

            SkipTo(";");
            return;
        }

        if (Is("extern") && At(1)?.Kind == CTokenKind.Text)
        {
            _at += 2;
            if (Eat("{")) DeclarationsInsideBraces(owner);

            return;
        }

        if (Is("typedef"))
        {
            _at++;
            var underlying = TypeName(out var tag);
            if (tag is not null) ReadStructBody(tag);

            // The names a typedef gives, up to the semicolon.
            while (!Is(";") && !AtEnd)
            {
                if (Current.Kind == CTokenKind.Identifier && (IsAhead(1, ";") || IsAhead(1, ",")))
                {
                    _typedefs.Add(Current.Text);
                    if (tag is not null && _structs.TryGetValue(tag, out var fields)) _structs[Current.Text] = fields;
                }

                _at++;
            }

            Eat(";");
            return;
        }

        if ((Is("struct") || Is("union") || Is("class")) && At(1)?.Kind == CTokenKind.Identifier &&
            (IsAhead(2, "{") || IsAhead(2, ":") && cpp || IsAhead(2, ";")))
        {
            var isClass = Is("class");
            _at++;
            var nameToken = Current;
            var name = Take().Text;
            _typedefs.Add(name);

            if (Eat(";")) return;

            var bases = new List<string>();
            if (Eat(":"))
            {
                while (!Is("{") && !AtEnd)
                {
                    if (Current.Kind == CTokenKind.Identifier) bases.Add(Current.Text);
                    _at++;
                }
            }

            ReadStructBody(name, bases, isClass || cpp, From(nameToken));
            SkipTo(";");
            return;
        }

        if (Is("enum"))
        {
            _at++;
            if (Current.Kind == CTokenKind.Identifier) _typedefs.Add(Take().Text);
            if (Eat("{"))
            {
                long next = 0;
                while (!Is("}") && !AtEnd)
                {
                    if (Current.Kind == CTokenKind.Identifier)
                    {
                        var name = Take().Text;
                        if (Eat("=") && Current.Kind == CTokenKind.Number && Current.Value is long given) next = given;
                        _constants[name] = next++;
                    }

                    if (!Is("}")) _at++;
                }

                Expect("}");
            }

            SkipTo(";");
            return;
        }

        // A constructor or destructor written outside its class has no type of its own: Tree234::~Tree234() { ... },
        // Counter::Counter(int start) : count(start) { ... }. Read as a type, the rest of the file up to the end of
        // its namespace was skipped, with every method written there.
        if (cpp && Current.Kind == CTokenKind.Identifier && IsAhead(1, "::") &&
            (IsAhead(2, "~") || TokenAt(_at + 2) is { Kind: CTokenKind.Identifier } same && same.Text == Current.Text && IsAhead(3, "(")))
        {
            var className = Take().Text;
            _at++;
            Eat("~");
            var specialToken = Current;
            var specialName = Take().Text;
            if (Is("("))
            {
                var parameters = Parameters();
                while (Current.Kind == CTokenKind.Keyword && Ignored.Contains(Current.Text)) _at++;
                SkipInitialiserList();
                if (Is("{"))
                {
                    ReadFunction(specialToken, specialName, className, new CType("void", 0, []), parameters);
                    return;
                }
            }

            SkipTo(";");
            return;
        }

        // An ordinary declaration: a type, then names, and possibly a body.
        if (!StartsType())
        {
            SkipTo(";");
            return;
        }

        var type = TypeName(out var structTag);
        if (structTag is not null) ReadStructBody(structTag);

        while (!AtEnd && Reading())
        {
            var stars = Stars();
            if (Is(";"))
            {
                _at++;
                return;
            }

            var nameToken = Current;
            string? memberOf = owner;

            if (Current.Kind is not (CTokenKind.Identifier or CTokenKind.Keyword))
            {
                SkipTo(";");
                return;
            }

            var name = Take().Text;
            if (cpp && name == "operator") name = OperatorName();

            // C++ writes a method outside its class as void Counter::add(int n).
            while (cpp && Is("::"))
            {
                _at++;
                memberOf = name;
                name = Current.Kind is CTokenKind.Identifier or CTokenKind.Keyword ? Take().Text : name;
                if (name == "operator") name = OperatorName();
            }

            if (Is("("))
            {
                var parameters = Parameters();
                while (Current.Kind == CTokenKind.Keyword && Ignored.Contains(Current.Text)) _at++;
                if (cpp) SkipInitialiserList();

                if (Is("{"))
                {
                    ReadFunction(nameToken, name, memberOf, type with { Pointers = stars }, parameters);
                    return;
                }

                SkipTo(";");
                return;
            }

            var dimensions = Dimensions();
            var variable = type with { Pointers = stars, Dimensions = dimensions };
            _scopes[0][name] = variable;

            if (Eat("=")) Initialiser(variable, Span(nameToken));
            if (Eat(",")) continue;

            SkipTo(";");
            return;
        }
    }

    /// <summary>
    /// The rest of an overloaded operator's name, once the keyword operator has been read: operator*, operator&lt;&lt;,
    /// operator==, operator() and operator[], or a conversion such as operator bool.
    /// </summary>
    private string OperatorName()
    {
        // operator() and operator[] are named by a pair of brackets, and the parameter list follows them.
        if (Is("(") && IsAhead(1, ")") && IsAhead(2, "("))
        {
            _at += 2;
            return "operator()";
        }

        if (Is("[") && IsAhead(1, "]"))
        {
            _at += 2;
            return "operator[]";
        }

        var written = new List<string>();
        while (!Is("(") && !Is(";") && !Is("{") && !AtEnd && Reading()) written.Add(Take().Text);

        var symbols = written.All(piece => piece.Length > 0 && !char.IsLetterOrDigit(piece[0]) && piece[0] != '_');
        return "operator" + (symbols ? string.Concat(written) : " " + string.Join(" ", written));
    }

    /// <summary>
    /// A template's arguments, from the &lt; to the &gt; that closes it. Two that close together - map&lt;string,
    /// vector&lt;int&gt;&gt; - arrive as one &gt;&gt;, and count as two. A semicolon or a brace never comes inside the
    /// arguments, so meeting one means the &lt; was not a template's after all, and reading stops there.
    /// </summary>
    private void SkipAngles()
    {
        var depth = 0;
        while (!AtEnd && !Is(";") && !Is("{") && !Is("}"))
        {
            if (Is("<")) depth++;
            else if (Is(">") || Is(">>"))
            {
                depth -= Is(">>") ? 2 : 1;
                _at++;
                if (depth <= 0) return;
                continue;
            }

            _at++;
        }
    }

    /// <summary>
    /// A constructor's initialiser list, up to the brace that opens its body: : items({{item, 0, 0}}), count(1). Each
    /// value is read whole, as it may hold braces of its own - and so may one given in braces, count{1} - so the
    /// first brace is not taken for the body, which read the rest of the class as the constructor's code.
    /// </summary>
    private void SkipInitialiserList()
    {
        if (!Eat(":")) return;

        while (!AtEnd && Reading())
        {
            // The member or base class given a value, which may be qualified or a template: std::vector<int>(size).
            while (!AtEnd && !Is("(") && !Is("{") && !Is(";") && !Is("}"))
            {
                if (Is("<")) SkipAngles();
                else _at++;
            }

            if (!Is("(") && !Is("{")) return;
            SkipGroup();
            Eat("..."); // a pack expansion: Base<Kinds>(values)...
            if (!Eat(",")) return;
        }
    }

    /// <summary>A bracketed group read whole: ( ... ), { ... } or [ ... ], with everything inside it, however deep.</summary>
    private void SkipGroup()
    {
        var depth = 0;
        do
        {
            if (Is("(") || Is("{") || Is("[")) depth++;
            else if (Is(")") || Is("}") || Is("]")) depth--;
            _at++;
        }
        while (depth > 0 && !AtEnd);
    }

    private void SkipTo(string text, bool keep)
    {
        while (!AtEnd && !Is(text)) _at++;
        if (!keep) Eat(text);
    }

    /// <summary>The fields and, in C++, the methods a struct or class holds.</summary>
    /// <param name="declaredAt">Where its name is written - struct Point, class Inventory - when it is read there.</param>
    private void ReadStructBody(string name, List<string>? bases = null, bool asClass = false, SourceSpan? declaredAt = null)
    {
        if (!Is("{")) return;

        _at++;
        var fields = new List<IrField>();
        var methods = new List<IrFunction>();
        var outer = _owner;
        _owner = name;

        while (!Is("}") && !AtEnd && Reading())
        {
            if (Eat(";")) continue;

            if ((Is("public") || Is("private") || Is("protected")) && IsAhead(1, ":"))
            {
                _at += 2;
                continue;
            }

            var before = _at;
            var start = Current;

            if (Is("template"))
            {
                _at++;
                SkipAngles();
                SkipBlock();
                continue;
            }

            if (!StartsType() && Current.Kind != CTokenKind.Identifier)
            {
                _at++;
                continue;
            }

            // A constructor or destructor has no type of its own, and may follow words that only say how it is
            // called - explicit Node(int64_t item), virtual ~Node() - which were taken for its type, and the name for a field's.
            var nameAt = _at;
            while (TokenAt(nameAt) is { Kind: CTokenKind.Keyword } word && Ignored.Contains(word.Text)) nameAt++;
            var isSpecial = cpp && (TextAt(nameAt) == "~" ||
                                    TokenAt(nameAt) is { Kind: CTokenKind.Identifier } named && named.Text == name && TextAt(nameAt + 1) == "(");
            if (isSpecial) _at = nameAt;
            var type = isSpecial ? new CType("void", 0, []) : TypeName(out var nested);
            if (isSpecial) Eat("~");

            while (!Is(";") && !AtEnd && Reading())
            {
                var stars = Stars();
                if (Current.Kind is not (CTokenKind.Identifier or CTokenKind.Keyword)) break;

                var memberToken = Current;
                var memberName = Take().Text;
                if (cpp && memberName == "operator") memberName = OperatorName();

                if (Is("("))
                {
                    var parameters = Parameters();
                    while (Current.Kind == CTokenKind.Keyword && Ignored.Contains(Current.Text)) _at++;
                    if (Eat("=")) _at++; // = 0 for a pure virtual method
                    SkipInitialiserList();

                    if (Is("{"))
                    {
                        var method = ReadFunction(memberToken, memberName, name, type with { Pointers = stars }, parameters, add: false);
                        methods.Add(method);
                    }
                    else
                    {
                        SkipTo(";", keep: true);
                    }

                    break;
                }

                var dimensions = Dimensions();
                Expr? initial = null;
                if (Eat("=")) initial = Assignment();
                else if (cpp && Is("{")) initial = BracedFieldValue(type with { Pointers = stars, Dimensions = dimensions }, From(memberToken));
                fields.Add(new IrField(From(memberToken), memberName, (type with { Pointers = stars, Dimensions = dimensions }).Ir, initial, false));

                if (!Eat(",")) break;
            }

            Eat(";");
            if (_at == before) _at++;
        }

        Expect("}");
        _owner = outer;
        _structs[name] = fields;
        if (methods.Count > 0 || asClass) _classes.Add(new IrClass(declaredAt ?? SourceSpan.None, name, bases ?? [], fields, methods));
    }

    /// <summary>
    /// What a field given its first value in braces starts with: Node *root_{nullptr} and int64_t count{0} hold the one
    /// value written, and {} the zero a number or pointer starts at; a class's own type, Point corner{1, 2}, is made
    /// from the values. Read as a field with no value, its closing brace was taken for the end of the class.
    /// </summary>
    private Expr? BracedFieldValue(CType type, SourceSpan span)
    {
        var braced = Initialiser(type, span);
        var single = type.Dimensions.Count == 0 && (type.IsPointer || IsWholeNumber(type.Name) || IsRealNumber(type.Name));
        return braced switch
        {
            CollectionLiteral { Items: [] } or NewObject { Arguments: [] } when single => null,
            CollectionLiteral { Items: [var only] } when single => only,
            NewObject { Arguments: [{ Value: var only }] } when single => only,
            _ => braced,
        };
    }

    private bool StartsType()
    {
        if (Current.Kind == CTokenKind.Keyword && TypeWords.Contains(Current.Text)) return true;
        if (Current.Kind != CTokenKind.Identifier) return false;
        if (_typedefs.Contains(Current.Text)) return true;

        // A name followed by another name, a star or a reference is a type: MyType value, MyType *p - and in C++, one
        // followed by an operator it overloads: Ratio operator*(const Ratio &a, const Ratio &b).
        return At(1) is { Kind: CTokenKind.Identifier } || IsAhead(1, "*") && At(2)?.Kind == CTokenKind.Identifier ||
               cpp && (At(1) is { Kind: CTokenKind.Keyword, Text: "operator" } || StartsCppType());
    }

    /// <summary>
    /// A C++ type written with its namespace, its template's arguments or as a reference, and the name it declares:
    /// std::vector&lt;int&gt; numbers, map&lt;string, int&gt;::iterator found, Item &amp;item. Read as an expression
    /// instead, std::vector &lt; int &gt; numbers is two comparisons. Only a name followed by what can follow a declared
    /// name - a semicolon, =, braces, brackets, a comma or a colon - is taken for one.
    /// </summary>
    private bool StartsCppType()
    {
        var at = _at + 1;
        while (true)
        {
            if (TextAt(at) == "<" && PastAngles(at) is var after && after > at) at = after;
            if (TextAt(at) == "::" && TokenAt(at + 1) is { Kind: CTokenKind.Identifier })
            {
                at += 2;
                continue;
            }

            break;
        }

        var qualified = at > _at + 1;
        while (TextAt(at) is "*" or "&" or "&&" || TokenAt(at) is { Kind: CTokenKind.Keyword, Text: "const" }) at++;

        // A plain name followed by another name was already a type; here something must have been added to it. What it
        // declares is a name, or an operator it overloads: std::ostream &operator<<(std::ostream &out, ...).
        if (!qualified && TextAt(at - 1) is not ("&" or "&&")) return false;
        return TokenAt(at) is { Kind: CTokenKind.Identifier } && TextAt(at + 1) is ";" or "=" or "{" or "(" or "," or "[" or ":" ||
               TokenAt(at) is { Kind: CTokenKind.Keyword, Text: "operator" };
    }

    private CToken? TokenAt(int index) => index >= 0 && index < tokens.Count ? tokens[index] : null;

    private string? TextAt(int index) => TokenAt(index) is { Kind: CTokenKind.Punctuator or CTokenKind.Keyword or CTokenKind.Identifier } token ? token.Text : null;

    /// <summary>
    /// The position just past the template arguments that open at <paramref name="open"/>, looking ahead without moving.
    /// Two closing together arrive as one &gt;&gt;. Where they cannot be template arguments - a semicolon or a brace
    /// comes first - the position given back is <paramref name="open"/> itself.
    /// </summary>
    private int PastAngles(int open)
    {
        var depth = 0;
        for (var at = open; at < tokens.Count; at++)
        {
            switch (TextAt(at))
            {
                case "<":
                    depth++;
                    break;
                case ">":
                    depth--;
                    break;
                case ">>":
                    depth -= 2;
                    break;
                case ";" or "{" or "}":
                    return open;
            }

            if (depth <= 0) return at + 1;
        }

        return open;
    }

    /// <summary>The name of a type, gathering the words that make it up; the tag of a struct written inline comes back separately.</summary>
    private CType TypeName(out string? structTag)
    {
        structTag = null;
        var words = new List<string>();

        while (!AtEnd)
        {
            if (Current.Kind == CTokenKind.Keyword && Ignored.Contains(Current.Text))
            {
                _at++;
                continue;
            }

            if (Is("struct") || Is("union") || Is("class"))
            {
                _at++;
                if (Current.Kind == CTokenKind.Identifier)
                {
                    var tag = Take().Text;
                    words.Add(tag);
                    _typedefs.Add(tag);
                    if (Is("{")) structTag = tag;
                }
                else if (Is("{"))
                {
                    structTag = $"struct at line {Current.Line}";
                    words.Add(structTag);
                }

                continue;
            }

            if (Current.Kind == CTokenKind.Keyword && TypeWords.Contains(Current.Text))
            {
                words.Add(Take().Text);
                continue;
            }

            if (Current.Kind == CTokenKind.Identifier && words.Count == 0)
            {
                words.Add(Take().Text);

                // A name reached through namespaces and templates - std::map<std::string, int>::size_type - is known by
                // its last part.
                while (cpp)
                {
                    if (Is("<"))
                    {
                        SkipAngles();
                        continue;
                    }

                    if (Is("::") && At(1) is { Kind: CTokenKind.Identifier or CTokenKind.Keyword })
                    {
                        _at++;
                        words[^1] = Take().Text;
                        continue;
                    }

                    break;
                }

                continue;
            }

            break;
        }

        return new CType(Named(words), 0, []);
    }

    /// <summary>What the IR calls a C type, so its range and kind are known: unsigned char is a byte, size_t a large whole number.</summary>
    private static string Named(IReadOnlyList<string> words)
    {
        if (words.Count == 0) return "?";

        var text = string.Join(" ", words);
        var unsigned = words.Contains("unsigned");

        return text switch
        {
            _ when text.Contains("double") || text.Contains("float") => "double",
            _ when text.Contains("bool") || text.Contains("_Bool") => "bool",
            "void" => "void",
            _ when text.Contains("char") => unsigned ? "byte" : "sbyte",
            _ when text.Contains("short") => unsigned ? "ushort" : "short",
            _ when text.Contains("long") => unsigned ? "ulong" : "long",
            _ when text.Contains("int") => unsigned ? "uint" : "int",
            "size_t" or "uintptr_t" or "uint64_t" => "ulong",
            "ssize_t" or "ptrdiff_t" or "int64_t" => "long",
            "int32_t" => "int",
            "uint32_t" => "uint",
            "int16_t" => "short",
            "uint16_t" => "ushort",
            "int8_t" => "sbyte",
            "uint8_t" => "byte",
            "string" or "wstring" => "string",
            "vector" or "list" or "deque" or "array" => "list",
            "map" or "unordered_map" => "dict",
            "set" or "unordered_set" => "set",
            _ => words[^1],
        };
    }

    /// <summary>
    /// The stars after a type, counted, and the C++ reference marks among them passed over: the &amp; of int&amp; n and the
    /// &amp;&amp; of auto&amp;&amp; n, which <see cref="ReadSince"/> can still find.
    /// </summary>
    private int Stars()
    {
        var stars = 0;
        while (Is("*") || Is("&") || cpp && Is("&&") && FollowsAType() || Current.Kind == CTokenKind.Keyword && Ignored.Contains(Current.Text))
        {
            if (Is("*")) stars++;
            _at++;
        }

        return stars;
    }

    /// <summary>
    /// Whether the &amp;&amp; here comes straight after what can only be a type - auto&amp;&amp; item, std::string&amp;&amp; text,
    /// Item&amp;&amp; made - so declares a reference, rather than after a value it tests: ok &amp;&amp; run().
    /// </summary>
    private bool FollowsAType() => TokenAt(_at - 1) is { } before &&
        (before.Kind == CTokenKind.Keyword && TypeWords.Contains(before.Text) || before.Text is ">" or ">>" ||
         before.Kind == CTokenKind.Identifier && (_typedefs.Contains(before.Text) || TextAt(_at - 2) == "::"));

    /// <summary>Whether what follows is a name wrapped for a function pointer: (*name)(...).</summary>
    private bool FunctionPointer()
    {
        if (!Is("(") || !IsAhead(1, "*")) return false;

        _at += 2;
        while (Is("*")) _at++;
        return true;
    }

    private List<Expr?> Dimensions()
    {
        var dimensions = new List<Expr?>();
        while (Is("["))
        {
            _at++;
            dimensions.Add(Is("]") ? null : Expression());
            Expect("]");
        }

        return dimensions;
    }

    private List<IrParameter> Parameters()
    {
        var parameters = new List<IrParameter>();
        Expect("(");

        while (!Is(")") && !AtEnd && Reading())
        {
            var mark = _at;
            var start = Current;

            if (Eat("..."))
            {
                parameters.Add(new IrParameter(Span(start), "...", IrType.Unknown, null, ParameterKind.Rest));
                break;
            }

            if (!StartsType() && Current.Kind != CTokenKind.Identifier)
            {
                _at++;
                continue;
            }

            var type = TypeName(out _);
            var stars = Stars();

            // int& n and auto&& n can be written through; const int& n and const std::string& s cannot, though const int*& p
            // can, its const being the pointed-to value's.
            var byReference = cpp && ReadSince(mark, ReferenceMark) && !(ReadSince(mark, ConstWord) && !ReadSince(mark, PointerMark));
            if (FunctionPointer()) stars++;
            string? name = null;

            if (Current.Kind is CTokenKind.Identifier) name = Take().Text;
            if (stars > 0 && Is(")") && IsAhead(1, "(")) SkipBalanced();

            var dimensions = Dimensions();
            var whole = type with { Pointers = stars + (dimensions.Count > 0 ? 1 : 0), Dimensions = [] };

            if (Eat("=")) Assignment();

            if (name is not null) parameters.Add(new IrParameter(From(start), name, whole.Ir) { ByReference = byReference });
            else if (type.Name != "void") parameters.Add(new IrParameter(From(start), $"_{parameters.Count}", whole.Ir) { ByReference = byReference });

            if (_at == mark) _at++;
            if (!Eat(",")) break;
        }

        Expect(")");
        return parameters;
    }

    /// <summary>Skips the brackets that finish a function pointer's shape.</summary>
    private void SkipBalanced()
    {
        _at++;
        var depth = 0;
        while (!AtEnd)
        {
            if (Is("(")) depth++;
            else if (Is(")"))
            {
                depth--;
                _at++;
                if (depth == 0) return;
                continue;
            }

            _at++;
        }
    }

    private IrFunction ReadFunction(CToken start, string name, string? owner, CType returns, List<IrParameter> parameters, bool add = true,
        string? enclosedBy = null)
    {
        // Each function's variables are its own, so only a name declared again within it needs a name of its own - or
        // one that would hide a global or a function, which its code can reach as well.
        if (_scopes.Count == 1)
        {
            _taken.Clear();
            _taken.UnionWith(_scopes[0].Keys);
            _taken.UnionWith(_functions.Select(function => function.Name));
        }

        EnterScope();
        foreach (var parameter in parameters)
        {
            _scopes[^1][parameter.Name] = new CType(parameter.Type.Name.TrimEnd('*'), parameter.Type.Name.Count(c => c == '*'), []);
            _irNames[^1][parameter.Name] = parameter.Name;
            _taken.Add(parameter.Name);
        }

        var (outerOwner, outerFunction, outerGoto) = (_owner, _function, _hasGoto);
        _owner = owner;
        _function = owner is null ? name : $"{owner}.{name}";
        _hasGoto = ContainsGoto();

        var body = Block();

        (_owner, _function, _hasGoto) = (outerOwner, outerFunction, outerGoto);
        LeaveScope();

        var function = new IrFunction(From(start), name, owner, parameters, returns.Ir, body)
        {
            IsStatic = owner is null, EnclosedBy = enclosedBy, AddressTaken = AddressesTaken(body),
        };
        if (add) _functions.Add(function);
        return function;
    }

    /// <summary>
    /// The variables whose address the function hands out - &end to strtol, &value to scanf - which whatever is given the
    /// address can change, so their values are never taken as known.
    /// </summary>
    private static List<string> AddressesTaken(IReadOnlyList<Stmt> body) =>
        IrWalk.Statements(body).SelectMany(IrWalk.Expressions).SelectMany(IrWalk.Within)
            .OfType<Opaque>().Where(taken => taken.What == "address of" && taken.Parts.Count == 1)
            .Select(taken => AddressedVariable(taken.Parts[0])).OfType<string>()
            .Distinct(StringComparer.Ordinal).ToList();

    /// <summary>The variable an address points into: x for &x, &x.count and &x[i].</summary>
    private static string? AddressedVariable(Expr addressed) => addressed switch
    {
        Name name => name.Identifier,
        Member member => AddressedVariable(member.Target),
        ElementAccess element => AddressedVariable(element.Target),
        _ => null,
    };

    /// <summary>
    /// An if's condition. C++ lets it declare what it tests - if (auto found = find(key)) - or run a declaration first
    /// and test after it - if (auto found = find(key); found != end). The declaration comes back to run before the test,
    /// and the test is then of the variable, or of what is written after the semicolon.
    /// </summary>
    private (List<Stmt> Setup, Expr Condition) Condition()
    {
        if (!cpp || !StartsType() || !DeclaresBeforeTheEnd()) return ([], Expression());

        var start = Current;
        var setup = LocalDeclaration(Span(start));
        var ranStatementFirst = TokenAt(_at - 1) is { Text: ";" };

        if (ranStatementFirst) return (setup, Expression());
        return setup.LastOrDefault() is Declare { Variable: var tested } ? (setup, new Name(Span(start), tested)) : (setup, Opaque.Of(Span(start), "value"));
    }

    /// <summary>
    /// Whether what follows sets a variable up before the condition ends: an = or a brace at the top level. Without one,
    /// if (a * b) multiplies - it does not declare b.
    /// </summary>
    private bool DeclaresBeforeTheEnd()
    {
        var depth = 0;
        for (var at = _at; at < tokens.Count; at++)
        {
            var text = TextAt(at);
            if (text is "(" or "[") depth++;
            else if (text is ")" or "]" && --depth < 0) return false;
            else if (depth == 0 && text is ";") return false;
            else if (depth == 0 && text is "=" or "{") return true;
        }

        return false;
    }

    /// <summary>
    /// A C++ lambda - [captures](parameters) { body } - which is a function of its own, written inside the one around it.
    /// That one's variables it captures by reference it can change, so the analysis of the outer function forgets them
    /// wherever the lambda may have run.
    /// </summary>
    private Expr Lambda(CToken start)
    {
        // The captures say how the outer variables are reached, not which: the body's own names say that.
        var depth = 0;
        do
        {
            if (Is("[")) depth++;
            else if (Is("]")) depth--;
            _at++;
        }
        while (depth > 0 && !AtEnd);

        var parameters = Is("(") ? Parameters() : [];

        // mutable, noexcept, an -> and the type it returns: nothing the body's code depends on.
        while (!Is("{") && !Is(";") && !Is(")") && !AtEnd) _at++;
        if (!Is("{")) return Opaque.Of(From(start), "lambda expression");

        var name = $"lambda at line {start.Line}";
        for (var again = 2; !_named.Add(name); again++) name = $"lambda at line {start.Line} ({again})";

        var function = ReadFunction(start, name, owner: null, CType.Unknown, parameters, enclosedBy: _function);
        return Opaque.Of(function.Span, "lambda expression");
    }

    /// <summary>Whether the body that starts here jumps with goto, which is read the way C# reads it: the path ends and the label forgets.</summary>
    private bool ContainsGoto()
    {
        var depth = 0;
        for (var i = _at; i < tokens.Count; i++)
        {
            if (tokens[i].Text == "{" && tokens[i].Kind == CTokenKind.Punctuator) depth++;
            else if (tokens[i].Text == "}" && tokens[i].Kind == CTokenKind.Punctuator)
            {
                depth--;
                if (depth == 0) return false;
            }
            else if (tokens[i].Kind == CTokenKind.Keyword && tokens[i].Text == "goto")
            {
                return true;
            }
        }

        return false;
    }

    // ---- Statements ----

    private List<Stmt> Block() => InScope(() =>
    {
        var body = new List<Stmt>();
        if (!Eat("{")) return Statement().ToList();

        while (!Is("}") && !AtEnd && Reading()) body.AddRange(Statement());
        Expect("}");
        return body;
    });

    private IEnumerable<Stmt> Statement()
    {
        if (_depth > 150)
        {
            Problem ??= $"line {Current.Line}: the code is nested too deeply to read";
            return [];
        }

        _depth++;
        var before = _at;
        try
        {
            var statements = Statements();

            // Whatever happens, a statement moves on: a reader that stands still would never finish.
            if (_at == before && !AtEnd) _at++;
            return statements;
        }
        finally
        {
            _depth--;
        }
    }

    private IEnumerable<Stmt> Statements()
    {
        var start = Current;
        var span = Span(start);

        if (Is("{")) return Block();
        if (Eat(";")) return [];

        switch (start.Text)
        {
            case "if":
                _at++;
                return InScope(() =>
                {
                    Expect("(");
                    var (setup, condition) = Condition();
                    Expect(")");
                    var then = Block();
                    var otherwise = Eat("else") ? Block() : [];
                    return [.. setup, new If(span, condition, then, otherwise)];
                });

            case "while":
                _at++;
                Expect("(");
                var test = Expression();
                Expect(")");
                return [new While(span, test, Loop(), [])];

            case "do":
                _at++;
                var body = Loop();
                Expect("while");
                Expect("(");
                var doTest = Expression();
                Expect(")");
                Eat(";");
                return [new While(span, doTest, body, [], TestsFirst: false)];

            case "for":
                _at++;
                return ForStatement(span);

            case "switch":
                _at++;
                return SwitchStatement(span);

            case "return":
                _at++;
                var returned = Is(";") ? null : Expression();
                Eat(";");
                return [new Return(span, returned)];

            case "break":
                _at++;
                Eat(";");
                return [new Break(span, _breaks.Count > 0 ? _breaks[^1] : null)];

            case "continue":
                _at++;
                Eat(";");
                return [new Continue(span, null)];

            case "goto":
                _at++;
                if (Current.Kind == CTokenKind.Identifier) _at++;
                Eat(";");
                return [new Return(span, null)];

            case "throw" when cpp:
                _at++;
                var thrown = Is(";") ? null : Expression();
                Eat(";");
                return [new Throw(span, thrown)];

            case "try" when cpp:
                _at++;
                var attempted = Block();
                var handlers = new List<Handler>();
                while (Eat("catch"))
                {
                    var caught = Span(Current);
                    string? variable = null;
                    if (Eat("("))
                    {
                        if (StartsType()) TypeName(out _);
                        Stars();
                        if (Current.Kind == CTokenKind.Identifier) variable = Take().Text;
                        SkipTo(")");
                    }

                    handlers.Add(new Handler(caught, [], variable, Block()));
                }

                return [new Try(span, attempted, handlers, [], [])];

            case "delete" when cpp:
                _at++;
                if (Is("[")) { _at++; Expect("]"); }
                var freed = Expression();
                Eat(";");
                return [new Evaluate(span, new Call(From(start), new Name(span, "delete"), [new Argument(null, freed)]))];

            case "case":
                _at++;
                var label = Expression();
                Expect(":");
                return [new OpaqueStmt(span, "case", [], [label])];

            case "default" when IsAhead(1, ":"):
                _at += 2;
                return [new OpaqueStmt(span, "default", [], [])];
        }

        // A label: a name followed by a colon.
        if (start.Kind == CTokenKind.Identifier && IsAhead(1, ":") && !IsAhead(1, "::"))
        {
            _at += 2;
            List<Stmt> forgets = _hasGoto ? [new OpaqueStmt(span, "goto target", _scopes.SelectMany(s => s.Keys).Distinct().ToList(), [])] : [];
            return [.. forgets, new Labeled(span, start.Text, Statement().ToList())];
        }

        if (StartsType() && !(Current.Kind == CTokenKind.Identifier && IsAhead(1, "("))) return LocalDeclaration(span);

        var expression = Expression();
        Eat(";");

        // exit, _Exit, quick_exit and abort never return to the code that calls them, so nothing after one runs.
        if (expression is Call
            {
                Callee: Name { Identifier: "exit" or "_Exit" or "quick_exit" or "abort" } or
                        Member { Target: Name { Identifier: "std" }, MemberName: "exit" or "_Exit" or "quick_exit" or "abort" or "terminate" },
            } stopping)
            return [new Throw(From(start), new NewObject(stopping.Span, IrType.Named(stopping.CalleeName!), stopping.Arguments))];

        // assert(x) stops the program when x is false - it calls abort, unless NDEBUG leaves asserts out - so the code
        // after it runs only where x holds. Kept as a call, assert(tree != NULL); tree->value was read as going on with
        // tree NULL, and reported as going through a NULL pointer the line before had ruled out.
        if (expression is Call { Callee: Name { Identifier: "assert" }, Arguments: [{ Value: var asserted }] } assertCall &&
            _functions.All(defined => defined.Name != "assert"))
            return [new AssertThat(assertCall.Span, asserted, null) { StopsTheProgram = true }];

        return [new Evaluate(From(start), expression)];
    }

    private List<Stmt> Loop()
    {
        _breaks.Add(null);
        try
        {
            return Block();
        }
        finally
        {
            _breaks.RemoveAt(_breaks.Count - 1);
        }
    }

    private List<Stmt> LocalDeclaration(SourceSpan span)
    {
        var typeStart = _at;
        var type = TypeName(out var tag);
        var lifetime = ReadSince(typeStart, OutlastingStorage) ? Lifetime.Program : Lifetime.Call;
        var constantType = ReadSince(typeStart, ConstWord);
        if (tag is not null) ReadStructBody(tag);

        var statements = new List<Stmt>();

        while (!AtEnd && Reading())
        {
            var mark = _at;
            var stars = Stars();
            var declared = cpp && ReadSince(mark, ReferenceMark) ? Lifetime.Borrowed : lifetime;

            // auto [key, value] = entry; - one name for each part of the value, and nothing else declared with them.
            if (cpp && Is("["))
            {
                var start = Current;
                var names = BoundNames();
                Expr whole = Eat("=") ? Assignment() : Is("{") ? Initialiser(CType.Unknown, Span(start)) : Opaque.Of(Span(start), "value");
                foreach (var (boundToken, boundName) in names)
                    statements.Add(new Declare(Span(boundToken), boundName, IrType.Unknown, Opaque.Of(From(start), "part of a value", whole)) { Lifetime = declared });
                break;
            }

            var holdsFunction = FunctionPointer();
            if (holdsFunction) stars++;
            if (Current.Kind is not (CTokenKind.Identifier or CTokenKind.Keyword)) break;

            var nameToken = Take();

            if (holdsFunction)
            {
                // The rest of a function pointer's shape - ) (int, char *) - says nothing about the variable itself.
                while (!Is(";") && !Is(",") && !AtEnd && Reading()) _at++;
                statements.Add(new Declare(From(nameToken), Declare(nameToken.Text, type with { Pointers = stars }), IrType.Named("func"), null)
                {
                    Lifetime = declared,
                });
                if (!Eat(",")) break;
                continue;
            }
            var dimensions = Dimensions();
            var variable = type with { Pointers = stars, Dimensions = dimensions };
            var name = Declare(nameToken.Text, variable);

            Expr? initial = null;
            if (Eat("="))
            {
                initial = Initialiser(variable, Span(nameToken));

                // char name[20] = "abc" has the 20 places its brackets give, not the three letters written in it; without a
                // size, char s[] = "abc" has four - the letters' bytes and the zero that ends them.
                if (dimensions is [var size] && initial is Literal { Kind: LiteralKind.Text, Value: string letters })
                    initial = new NewObject(initial.Span, IrType.Named("array"),
                        [new Argument(null, size ?? new Literal(initial.Span, LiteralKind.Integer, (long)System.Text.Encoding.UTF8.GetByteCount(letters) + 1))]);
            }
            else if (Is("(") && cpp)
            {
                var arguments = Arguments();
                initial = new NewObject(From(nameToken), IrType.Named(variable.Name), arguments);
            }
            else if (Is("{") && cpp)
            {
                // C++ sets a variable up with braces too - vector<Item> items{{"pen", 3}, {"pad", 5}} - which are its
                // value, not a block of code.
                initial = Initialiser(variable, Span(nameToken));
            }
            else if (dimensions.Count > 0)
            {
                initial = new NewObject(From(nameToken), IrType.Named("array"), dimensions[0] is { } size ? [new Argument(null, size)] : []);
            }

            // A static is set up the first time only; on every later call it holds what the last one left, so its value
            // on the way in is not known.
            statements.Add(new Declare(From(nameToken), name, variable.Ir, declared == Lifetime.Program ? null : initial)
            {
                Lifetime = declared, Constant = constantType && stars == 0,
            });
            if (_at == mark) _at++;
            if (!Eat(",")) break;
        }

        Eat(";");
        return statements;
    }

    /// <summary>The names a C++ structured binding declares - [key, value] - each declared in the scope it is written in.</summary>
    private List<(CToken Token, string Name)> BoundNames()
    {
        var names = new List<(CToken Token, string Name)>();
        Expect("[");

        while (!Is("]") && !AtEnd && Reading())
        {
            if (Current.Kind is CTokenKind.Identifier or CTokenKind.Keyword)
            {
                var token = Take();
                names.Add((token, Declare(token.Text, CType.Unknown)));
            }
            else
            {
                _at++;
            }

            Eat(",");
        }

        Expect("]");
        return names;
    }

    /// <summary>The words that make a local's memory outlast the call: kept for the whole run, or for the thread's.</summary>
    private static readonly HashSet<string> OutlastingStorage = new(StringComparer.Ordinal) { "static", "extern", "_Thread_local", "thread_local" };

    private static readonly HashSet<string> ReferenceMark = new(StringComparer.Ordinal) { "&", "&&" };

    private static readonly HashSet<string> ConstWord = new(StringComparer.Ordinal) { "const" };

    private static readonly HashSet<string> PointerMark = new(StringComparer.Ordinal) { "*" };

    /// <summary>Whether any token read since <paramref name="from"/> is one of <paramref name="words"/>.</summary>
    private bool ReadSince(int from, HashSet<string> words)
    {
        for (var index = from; index < _at && index < tokens.Count; index++)
        {
            if (words.Contains(tokens[index].Text)) return true;
        }

        return false;
    }

    /// <summary>What a variable starts with: a value, or a list of values in braces.</summary>
    private Expr Initialiser(CType type, SourceSpan span)
    {
        if (!Is("{")) return Assignment();

        var start = Take();
        var items = new List<Expr>();
        var named = false;

        while (!Is("}") && !AtEnd && Reading())
        {
            var mark = _at;
            if (Eat(",")) continue;
            if (Is(".") || Is("["))
            {
                // A field or position named in the braces: .x = 1 or [2] = 3.
                named = true;
                while (!Is(",") && !Is("}") && !AtEnd) _at++;
                continue;
            }

            items.Add(Initialiser(type with { Dimensions = [] }, span));
            if (_at == mark) _at++;
            if (!Eat(",")) break;
        }

        Expect("}");
        if (type.Dimensions.Count > 0) return ArrayOf(type, items, named, From(start));

        return type.IsPointer
            ? new CollectionLiteral(From(start), CollectionKind.Array, items)
            : new NewObject(From(start), IrType.Named(type.Name), items.Select(i => new Argument(null, i)).ToList());
    }

    /// <summary>The most places an array written with fewer values than its size is filled out to, one zero at a time.</summary>
    private const int MostZeroesFilledIn = 64;

    /// <summary>
    /// An array set up from values in braces. Its size is the one in its brackets when it has one: int done[N] = {0} has N
    /// places, every one after those written being zero - not the one place written. Only without a size do the values
    /// give it: int points[] = {3, 5, 8} has three. A position named in the braces - [4] = 1 - is not read, so neither the
    /// values nor how many there are is then known from them.
    /// </summary>
    private static Expr ArrayOf(CType type, List<Expr> items, bool positionsNamed, SourceSpan span)
    {
        var sized = new NewObject(span, IrType.Named("array"), type.Dimensions[0] is { } given ? [new Argument(null, given)] : []);
        if (type.Dimensions[0] is not { } size) return positionsNamed ? sized : new CollectionLiteral(span, CollectionKind.Array, items);
        if (positionsNamed || size is not Literal { Kind: LiteralKind.Integer, Value: long places }) return sized;
        if (places == items.Count) return new CollectionLiteral(span, CollectionKind.Array, items);

        // The places not written hold zero. Only an array of plain numbers is filled out with them: a zero struct or
        // pointer is not a value the reader writes, so such an array keeps its size and leaves what it holds unknown.
        Literal? zero = type is { Pointers: 0, Dimensions.Count: 1 } && IsWholeNumber(type.Name) ? new Literal(span, LiteralKind.Integer, 0L)
            : type is { Pointers: 0, Dimensions.Count: 1 } && IsRealNumber(type.Name) ? new Literal(span, LiteralKind.Real, 0.0)
            : null;
        if (places < items.Count || places > MostZeroesFilledIn || zero is null) return sized;

        return new CollectionLiteral(span, CollectionKind.Array, [.. items, .. Enumerable.Repeat<Expr>(zero, (int)places - items.Count)]);
    }

    private static bool IsRealNumber(string type)
    {
        var words = type.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.Any(word => word is "float" or "double") && words.All(word => word is "float" or "double" or "long" or "const" or "volatile");
    }

    private IEnumerable<Stmt> ForStatement(SourceSpan span) => InScope(() =>
    {
        Expect("(");

        // C++ writes for (auto x : items) to walk a collection.
        var save = _at;
        if (cpp && StartsType())
        {
            TypeName(out _);
            Stars();
            if (Current.Kind == CTokenKind.Identifier && IsAhead(1, ":"))
            {
                var item = Take();
                var name = Declare(item.Text, CType.Unknown);
                _at++;
                var items = Expression();
                Expect(")");
                return [new ForEach(span, new Name(Span(item), name), items, Loop(), [])];
            }

            // for (const auto &[key, value] : entries) takes each item apart as it walks them.
            if (Is("["))
            {
                var start = Current;
                var names = BoundNames();
                if (Eat(":"))
                {
                    var items = Expression();
                    Expect(")");
                    var parts = names.Select(bound => (Expr)new Name(Span(bound.Token), bound.Name)).ToList();
                    return [new ForEach(span, new CollectionLiteral(From(start), CollectionKind.Tuple, parts), items, Loop(), [])];
                }
            }

            _at = save;
        }

        var setup = Is(";") ? [] : StartsType() ? LocalDeclaration(span) : [new Evaluate(span, Expression())];
        if (setup.Count > 0 && setup[^1] is Evaluate) Eat(";");
        else if (setup.Count == 0) Expect(";");

        var condition = Is(";") ? null : Expression();
        Expect(";");
        var step = Is(")") ? new List<Stmt>() : [new Evaluate(Span(Current), Expression())];
        Expect(")");

        return [new For(span, setup, condition, step, Loop())];
    });

    private IEnumerable<Stmt> SwitchStatement(SourceSpan span)
    {
        Expect("(");
        var subject = Expression();
        Expect(")");

        _breaks.Add(null);
        try
        {
            var body = Block();
            var cases = new List<SwitchCase>();
            var labels = new List<Expr>();
            var current = new List<Stmt>();
            var started = false;

            // default is the case with no labels, the one taken when no other matches - with a case beside it, case 1:
            // default:, too, as default takes that value anyway. Dropped, its code was read as the end of the case
            // above it, after that case's break or return, so it seemed never to run, and a value no case named seemed
            // to go past the switch.
            var gatheringDefault = false;

            foreach (var statement in body)
            {
                if (statement is OpaqueStmt { What: "case", Parts: [_] } or OpaqueStmt { What: "default" })
                {
                    if (started && current.Count > 0)
                    {
                        cases.Add(new SwitchCase(gatheringDefault ? [] : labels, current, FallsThrough: true));
                        labels = [];
                        current = [];
                        gatheringDefault = false;
                    }

                    if (statement is OpaqueStmt { What: "case", Parts: [var label] }) labels.Add(label);
                    else gatheringDefault = true;
                    started = true;
                    continue;
                }

                current.Add(statement);
            }

            if (started || current.Count > 0) cases.Add(new SwitchCase(gatheringDefault ? [] : labels, current, FallsThrough: false));
            return [new Switch(span, subject, cases)];
        }
        finally
        {
            _breaks.RemoveAt(_breaks.Count - 1);
        }
    }

    // ---- Expressions ----

    private Expr Expression()
    {
        var value = Assignment();

        while (Is(","))
        {
            var span = Span(Take());
            value = Opaque.Of(span, "one value then another", value, Assignment());
        }

        return value;
    }

    private Expr Assignment()
    {
        var start = Current;
        var target = Conditional();

        if (Current.Kind == CTokenKind.Punctuator && Current.Text is "=" or "+=" or "-=" or "*=" or "/=" or "%=" or "&=" or "|=" or "^=" or "<<=" or ">>=")
        {
            var op = Take().Text;
            var value = Assignment();
            var span = From(start);

            if (op == "=") return new AssignValue(span, target, value);

            var compound = op switch
            {
                "+=" => BinaryOperator.Add,
                "-=" => BinaryOperator.Subtract,
                "*=" => BinaryOperator.Multiply,
                "/=" => BinaryOperator.Divide,
                "%=" => BinaryOperator.Modulo,
                "&=" => BinaryOperator.BitAnd,
                "|=" => BinaryOperator.BitOr,
                "^=" => BinaryOperator.BitXor,
                "<<=" => BinaryOperator.ShiftLeft,
                _ => BinaryOperator.ShiftRight,
            };

            return new AssignValue(span, target, new Binary(span, compound, target, value));
        }

        return target;
    }

    private Expr Conditional()
    {
        var start = Current;
        var test = Chain(0);

        if (!Eat("?")) return test;

        var whenTrue = Is(":") ? test : Expression();
        Expect(":");
        var whenFalse = Conditional();
        return new Conditional(From(start), test, whenTrue, whenFalse);
    }

    private static readonly string[][] Levels =
    [
        ["||"],
        ["&&"],
        ["|"],
        ["^"],
        ["&"],
        ["==", "!="],
        ["<", ">", "<=", ">="],
        ["<<", ">>"],
        ["+", "-"],
        ["*", "/", "%"],
    ];

    private Expr Chain(int level)
    {
        if (level >= Levels.Length) return Unary();

        var start = Current;
        var left = Chain(level + 1);

        while (Current.Kind == CTokenKind.Punctuator && Levels[level].Contains(Current.Text))
        {
            var op = Take().Text;
            var right = Chain(level + 1);
            var span = From(start);

            var known = op switch
            {
                "||" => BinaryOperator.Or,
                "&&" => BinaryOperator.And,
                "|" => BinaryOperator.BitOr,
                "^" => BinaryOperator.BitXor,
                "&" => BinaryOperator.BitAnd,
                "==" => BinaryOperator.Equal,
                "!=" => BinaryOperator.NotEqual,
                "<" => BinaryOperator.Less,
                ">" => BinaryOperator.Greater,
                "<=" => BinaryOperator.LessOrEqual,
                ">=" => BinaryOperator.GreaterOrEqual,
                "<<" => BinaryOperator.ShiftLeft,
                ">>" => BinaryOperator.ShiftRight,
                "+" => BinaryOperator.Add,
                "-" => BinaryOperator.Subtract,
                "*" => BinaryOperator.Multiply,
                "/" => BinaryOperator.Divide,
                _ => BinaryOperator.Modulo,
            };

            // In C++ << and >> on anything but a whole number are the operators a class overloads - std::cout << x
            // writes, words >> word reads - not shifts of bits.
            if (cpp && op is "<<" or ">>" && !ShiftsBits(left))
            {
                left = op == ">>" ? ReadFromStream(left, right, span) : Opaque.Of(span, "written to a stream", left, right);
                continue;
            }

            left = new Binary(span, known, left, right);
        }

        return left;
    }

    /// <summary>
    /// Whether a C++ &lt;&lt; or &gt;&gt; shifts bits: its left side is plainly a whole number - written as one, a variable
    /// declared as one, or arithmetic. Anything else - std::cout, a string stream, a value whose type is not known here -
    /// is taken to be the operator a class overloads, which at worst loses the arithmetic, never invents a value.
    /// </summary>
    private bool ShiftsBits(Expr left) => left switch
    {
        Literal { Kind: LiteralKind.Integer or LiteralKind.Character } => true,
        Name { Identifier: var name } => Known(name) is { Pointers: 0, Dimensions.Count: 0 } type && IsWholeNumber(type.Name),
        Binary or Ir.Unary or Cast => true,
        _ => false,
    };

    private static bool IsWholeNumber(string type)
    {
        var words = type.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.Length > 0 && !words.Any(word => word is "float" or "double") && words.All(word => WholeNumberWords.Contains(word));
    }

    private static readonly HashSet<string> WholeNumberWords = new(StringComparer.Ordinal)
    {
        "char", "short", "int", "long", "signed", "unsigned", "bool", "_Bool", "const", "volatile", "size_t", "ssize_t", "ptrdiff_t",
        "int8_t", "int16_t", "int32_t", "int64_t", "uint8_t", "uint16_t", "uint32_t", "uint64_t", "intptr_t", "uintptr_t",
        "wchar_t", "char8_t", "char16_t", "char32_t",
    };

    /// <summary>
    /// stream &gt;&gt; value: the value is given what is read - a number or text typed at the keyboard when the stream is
    /// std::cin, of the kind the variable is declared as - and the stream is what the whole gives back, so reads chain:
    /// std::cin &gt;&gt; width &gt;&gt; height.
    /// </summary>
    private Expr ReadFromStream(Expr stream, Expr target, SourceSpan span)
    {
        var typed = ReadsTheKeyboard(stream) && target is Name { Identifier: var name } && Known(name) is { Pointers: 0, Dimensions.Count: 0 } type
            ? TypedKind(type.Name)
            : null;

        return Opaque.Of(span, "read from a stream", stream, new AssignValue(target.Span, target, Opaque.Of(target.Span, typed ?? "value read")));
    }

    /// <summary>std::cin itself, cin after using namespace std, or an earlier read from either in the same chain.</summary>
    private bool ReadsTheKeyboard(Expr stream) => stream switch
    {
        Member { Target: Name { Identifier: "std" }, MemberName: "cin" } => true,
        Name { Identifier: "cin" } => Known("cin") is null,
        Opaque { What: "read from a stream", Parts: [var earlier, ..] } => ReadsTheKeyboard(earlier),
        _ => false,
    };

    private static string? TypedKind(string type) =>
        IsWholeNumber(type) ? "typed whole number"
        : type.Split(' ').Any(word => word is "float" or "double") ? "typed number"
        : type is "string" or "std::string" ? "typed text"
        : null;

    private Expr Unary()
    {
        var start = Current;

        // Each span below is taken once the operand has been read, so that it covers the operand too: a finding quotes
        // the code by its span, and one taken first would quote the operator alone.
        switch (Current.Text)
        {
            case "!" or "-" or "+" or "~" when Current.Kind == CTokenKind.Punctuator:
                var prefix = Take().Text;
                var prefixed = Unary();
                var applied = prefix switch
                {
                    "!" => UnaryOperator.Not,
                    "-" => UnaryOperator.Negate,
                    "+" => UnaryOperator.Plus,
                    _ => UnaryOperator.BitNot,
                };
                return new Unary(From(start), applied, prefixed);
            case "*" when Current.Kind == CTokenKind.Punctuator:
                _at++;
                var pointer = Unary();
                return new Member(From(start), pointer, "*");
            case "&" when Current.Kind == CTokenKind.Punctuator:
                _at++;
                var addressed = Unary();
                return Opaque.Of(From(start), "address of", addressed);
            case "++" or "--" when Current.Kind == CTokenKind.Punctuator:
                var step = Take().Text;
                var operand = Unary();
                var stepSpan = From(start);
                return new AssignValue(stepSpan, operand,
                    new Binary(stepSpan, step == "++" ? BinaryOperator.Add : BinaryOperator.Subtract, operand, new Literal(stepSpan, LiteralKind.Integer, 1L)));
            case "sizeof":
                _at++;
                if (Is("("))
                {
                    var depth = 0;
                    while (!AtEnd)
                    {
                        if (Is("(")) depth++;
                        else if (Is(")"))
                        {
                            depth--;
                            _at++;
                            if (depth == 0) break;
                            continue;
                        }

                        _at++;
                    }
                }
                else
                {
                    Unary();
                }

                return Opaque.Of(From(start), "a size");
            case "new" when cpp:
                _at++;
                var made = TypeName(out _);
                Stars();
                if (Is("["))
                {
                    _at++;
                    var size = Is("]") ? null : Expression();
                    Expect("]");
                    return new NewObject(From(start), IrType.Named("array"), size is null ? [] : [new Argument(null, size)]);
                }

                var arguments = Is("(") ? Arguments() : [];
                if (Is("{")) SkipBlock();
                return Following(new NewObject(From(start), IrType.Named(made.Name), arguments), start);
            case "delete" when cpp:
                _at++;
                if (Is("[")) { _at++; Expect("]"); }
                var deleted = Unary();
                return new Call(From(start), new Name(Span(start), "delete"), [new Argument(null, deleted)]);
            case "static_cast" or "dynamic_cast" or "const_cast" or "reinterpret_cast" when cpp:
                _at++;
                SkipAngles();
                var cast = Is("(") ? Arguments() : [];
                return cast.Count == 1 ? cast[0].Value : Opaque.Of(From(start), "a cast");
        }

        // A cast: (type) value, where the type may spell out a whole shape such as void(*)(int).
        if (Is("(") && IsCastAhead())
        {
            _at++;
            var type = TypeName(out _);
            var stars = Stars();
            var shaped = !Is(")");
            while (!Is(")") && !AtEnd && Reading()) _at++;
            Expect(")");
            var value = Unary();
            return stars > 0 || shaped ? Opaque.Of(From(start), "a pointer", value) : new Cast(From(start), type.Ir, value);
        }

        return Postfix();
    }

    /// <summary>Whether the bracket here holds a type, which makes what follows a cast rather than a value in brackets.</summary>
    private bool IsCastAhead()
    {
        var at = _at + 1;
        if (at >= tokens.Count) return false;

        var token = tokens[at];
        var isType = token.Kind == CTokenKind.Keyword && TypeWords.Contains(token.Text) && token.Text is not ("sizeof" or "new" or "delete")
                     || token.Kind == CTokenKind.Identifier && _typedefs.Contains(token.Text);
        if (!isType) return false;

        // Find the closing bracket; a cast is followed by something to convert.
        var depth = 1;
        for (var i = at; i < tokens.Count; i++)
        {
            if (tokens[i].Text == "(" && tokens[i].Kind == CTokenKind.Punctuator) depth++;
            else if (tokens[i].Text == ")" && tokens[i].Kind == CTokenKind.Punctuator)
            {
                depth--;
                if (depth == 0)
                {
                    var next = i + 1 < tokens.Count ? tokens[i + 1] : null;
                    return next is not null && next.Kind != CTokenKind.Punctuator ||
                           next is { Kind: CTokenKind.Punctuator } && next.Text is "(" or "*" or "&" or "-" or "!" or "~";
                }
            }
        }

        return false;
    }

    private Expr Postfix()
    {
        var start = Current;
        return Following(Primary(), start);
    }

    private Expr Following(Expr value, CToken start)
    {
        while (true)
        {
            if (Is("."))
            {
                _at++;
                var name = Current.Kind is CTokenKind.Identifier or CTokenKind.Keyword ? Take().Text : "?";
                value = new Member(From(start), value, name);
                continue;
            }

            if (Is("->"))
            {
                _at++;
                var name = Current.Kind is CTokenKind.Identifier or CTokenKind.Keyword ? Take().Text : "?";
                value = new Member(From(start), value, name);
                continue;
            }

            if (Is("["))
            {
                _at++;
                var key = Expression();
                Expect("]");
                value = new ElementAccess(From(start), value, key);
                continue;
            }

            if (Is("("))
            {
                // The arguments are read before the span is taken, so the call's span runs to its closing bracket.
                var arguments = Arguments();
                value = new Call(From(start), value, arguments);
                continue;
            }

            if (Is("++") || Is("--"))
            {
                var step = Take().Text;
                var span = From(start);
                value = new AssignValue(span, value,
                    new Binary(span, step == "++" ? BinaryOperator.Add : BinaryOperator.Subtract, value, new Literal(span, LiteralKind.Integer, 1L)),
                    ValueBeforeAssigning: true);
                continue;
            }

            if (cpp && Is("::"))
            {
                _at++;
                var name = Current.Kind is CTokenKind.Identifier ? Take().Text : "?";
                value = new Member(From(start), value, name);
                continue;
            }

            // A template's arguments before a call - extract_byte<uint32_t>(512, 1), std::max<int>(a, b) - say which types
            // it is made for, not values. Read as two comparisons, the call was taken for a yes or no, which is never 2.
            if (cpp && Is("<") && value is Name or Member && TemplateArgumentsBeforeACall())
            {
                _at = PastAngles(_at);
                continue;
            }

            return value;
        }
    }

    /// <summary>
    /// Whether the &lt; here opens template arguments followed by a call: angle brackets closed before any semicolon or
    /// brace, holding only names, numbers, ::, commas, stars and ampersands, with a bracket straight after.
    /// </summary>
    private bool TemplateArgumentsBeforeACall()
    {
        var past = PastAngles(_at);
        if (past == _at || TextAt(past) != "(") return false;

        for (var inside = _at + 1; inside < past - 1; inside++)
        {
            if (TokenAt(inside) is not { } token) return false;
            if (token.Kind is CTokenKind.Identifier or CTokenKind.Keyword or CTokenKind.Number) continue;
            if (token.Text is "::" or "," or "*" or "&" or "<" or ">" or ">>") continue;
            return false;
        }

        return true;
    }

    private List<Argument> Arguments()
    {
        var arguments = new List<Argument>();
        Expect("(");

        while (!Is(")") && !AtEnd && Reading())
        {
            var mark = _at;
            arguments.Add(new Argument(null, Assignment()));
            if (_at == mark) _at++;
            if (!Eat(",")) break;
        }

        Expect(")");
        return arguments;
    }

    private Expr Primary()
    {
        var start = Current;
        var span = Span(start);

        switch (start.Kind)
        {
            case CTokenKind.Number:
                _at++;
                return start.Value switch
                {
                    long whole => new Literal(span, LiteralKind.Integer, whole),
                    double real => new Literal(span, LiteralKind.Real, real),
                    _ => Opaque.Of(span, "a number"),
                };

            case CTokenKind.Text:
                _at++;
                var text = start.Value as string ?? "";
                while (Current.Kind == CTokenKind.Text) text += Take().Value as string ?? "";
                return new Literal(From(start), LiteralKind.Text, text);

            case CTokenKind.Character:
                _at++;
                return new Literal(span, LiteralKind.Integer, start.Value is long code ? code : 0L);

            case CTokenKind.Identifier:
                _at++;
                if (_constants.TryGetValue(start.Text, out var constant)) return new Literal(span, LiteralKind.Integer, constant);
                return new Name(span, Resolve(start.Text));
        }

        switch (start.Text)
        {
            case "(":
                _at++;
                var inner = Expression();
                Expect(")");
                return inner;

            case "[" when cpp:
                return Lambda(start);

            case "{":
                return Initialiser(CType.Unknown with { Dimensions = [null] }, span);

            case "true":
                _at++;
                return new Literal(span, LiteralKind.Boolean, true);

            case "false":
                _at++;
                return new Literal(span, LiteralKind.Boolean, false);

            case "nullptr" or "NULL":
                _at++;
                return new Literal(span, LiteralKind.Null, null);

            case "this":
                _at++;
                return new Name(span, "this");

            // Unary reads new, delete and the casts only in C++; in C they are names - a function called delete, a pointer
            // called new - and handing them to Unary there came straight back here without moving on, until the stack ran out.
            case "sizeof":
                return Unary();
            case "new" or "delete" or "static_cast" or "dynamic_cast" or "const_cast" or "reinterpret_cast" when cpp:
                return Unary();
        }

        if (start.Kind == CTokenKind.Keyword)
        {
            _at++;
            return new Name(span, start.Text);
        }

        Problem ??= $"line {start.Line}: Axiom cannot read `{start.Text}` here";
        _at++;
        return Opaque.Of(span, "value");
    }
}
