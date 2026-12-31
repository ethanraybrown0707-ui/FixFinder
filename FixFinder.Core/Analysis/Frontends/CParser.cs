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
internal sealed class CParser(string file, IReadOnlyList<CToken> tokens, bool cpp, CMacros macros, IReadOnlyList<IReadOnlyList<CToken>> leftOut, IReadOnlyList<IReadOnlyList<CToken>> assumed)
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
        "virtual", "explicit", "mutable", "friend", "noexcept", "override", "final", "typename",
    };

    /// <summary>The types C's own headers name, which a file that includes them does not say are types.</summary>
    private static readonly HashSet<string> TypesOfTheLibrary = new(StringComparer.Ordinal)
    {
        "int8_t", "int16_t", "int32_t", "int64_t", "uint8_t", "uint16_t", "uint32_t", "uint64_t", "intmax_t", "uintmax_t", "intptr_t", "uintptr_t",
        "int_fast8_t", "int_fast16_t", "int_fast32_t", "int_fast64_t", "uint_fast8_t", "uint_fast16_t", "uint_fast32_t", "uint_fast64_t",
        "int_least8_t", "int_least16_t", "int_least32_t", "int_least64_t", "uint_least8_t", "uint_least16_t", "uint_least32_t", "uint_least64_t",
        "size_t", "ssize_t", "ptrdiff_t", "wchar_t", "char8_t", "char16_t", "char32_t", "time_t", "clock_t", "va_list", "FILE",
    };

    private readonly List<IrFunction> _functions = [];
    private readonly List<IrClass> _classes = [];
    private readonly HashSet<string> _typedefs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<IrField>> _structs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _constants = new(StringComparer.Ordinal);

    /// <summary>The types that are an enum, whose values are whole numbers.</summary>
    private readonly HashSet<string> _enums = new(StringComparer.Ordinal);
    private readonly List<Dictionary<string, CType>> _scopes = [];

    /// <summary>For each scope, the name each variable declared in it has in the IR - its own, or one with a ' after it.</summary>
    private readonly List<Dictionary<string, string>> _irNames = [];
    private readonly List<string?> _breaks = [];
    private readonly HashSet<string> _taken = new(StringComparer.Ordinal);
    private string? _owner;
    private bool _hasGoto;

    /// <summary>What the macros used in the function being read give a value without being given it.</summary>
    private readonly HashSet<string> _setUnseen = new(StringComparer.Ordinal);

    /// <summary>What they read without being given it, as it is written.</summary>
    private readonly HashSet<string> _readUnseen = new(StringComparer.Ordinal);

    /// <summary>The functions the file writes with a name in capitals, as macros have.</summary>
    private IReadOnlySet<string>? _functionsInCapitals;

    /// <summary>The function being read, which a lambda written inside it is enclosed by.</summary>
    private string? _function;

    /// <summary>The names given to lambdas so far: two written on one line are told apart.</summary>
    private readonly HashSet<string> _named = new(StringComparer.Ordinal);
    private int _at;
    private int _depth;
    /// <summary>How many pieces of a file are read before it is given up on.</summary>
    private const int MostSteps = 4_000_000;

    private int _steps;

    public string? Problem { get; private set; }

    /// <summary>What was passed over whole, the rest of the file being read as it is.</summary>
    public List<string> PassedOver { get; } = [];

    public (IReadOnlyList<IrFunction> Functions, IReadOnlyList<IrClass> Classes) Parse()
    {
        EnterScope();

        while (!AtEnd && Reading()) NextDeclaration(owner: null);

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
        if (++_steps <= MostSteps) return true;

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

    private bool IsVariable(string name) => Known(name) is not null;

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
        while (!Is("}") && !AtEnd && Reading()) NextDeclaration(owner);

        Expect("}");
    }

    /// <summary>The next declaration outside every function. One that cannot be read is passed over by itself, and said to be, and the rest is read.</summary>
    private void NextDeclaration(string? owner)
    {
        // A ) or ] starts no declaration, and the one after it is a declaration of its own.
        if (Eat(")") || Eat("]")) return;

        var (start, before, functions, classes, scopes, said) = (Current, _at, _functions.Count, _classes.Count, _scopes.Count, PassedOver.Count);
        Declaration(owner);

        // What is no declaration's start is stepped over: without this, a namespace holding it went round for ever, and the check of that
        // program never finished.
        if (_at == before) _at++;

        // A brace never closed leaves no telling where anything after it belongs, so nothing of such a file is read.
        if (Problem is not { } problem || problem.EndsWith("the end of the file", StringComparison.Ordinal) || _steps > MostSteps) return;

        Problem = null;
        while (_scopes.Count > scopes) LeaveScope();
        _functions.RemoveRange(functions, _functions.Count - functions);
        _classes.RemoveRange(classes, _classes.Count - classes);
        (_at, _depth) = (before, 0);
        SkipDeclaration();
        if (_at == before) _at++;

        PassedOver.RemoveRange(said, PassedOver.Count - said);
        PassedOver.Add($"{problem}, so what is declared from line {start.Line} was not followed");
    }

    private void Declaration(string? owner)
    {
        if (Eat(";")) return;

        SkipAttributes();
        SkipMacrosBeforeAType();
        var start = Current;

        if (Is("template"))
        {
            _at++;
            SkipAngles();
            return;
        }

        if (Is("namespace") || Is("inline") && IsAhead(1, "namespace"))
        {
            // namespace files = std::filesystem; gives one another name, and holds nothing.
            while (!Is("{") && !Is(";") && !AtEnd) _at++;
            if (Eat("{")) DeclarationsInsideBraces(owner);
            else Eat(";");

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

            // using ll = long long
            if (Is("using") && At(1) is { Kind: CTokenKind.Identifier, Text: var given } && IsAhead(2, "="))
            {
                _at += 3;
                var underlying = TypeName(out _);
                if (Is(";") && !_numberTypes.ContainsKey(given))
                {
                    NamesANumber(given, underlying);
                    if (_numberTypes.ContainsKey(given)) _typedefs.Add(given);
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
            var ofAnEnum = Is("enum");
            var named = TypeName(out var tag);
            if (tag is not null) ReadStructBody(tag);

            // The names a typedef gives, up to the semicolon.
            while (!Is(";") && !AtEnd)
            {
                if (Current.Kind == CTokenKind.Identifier && (IsAhead(1, ";") || IsAhead(1, ",")))
                {
                    _typedefs.Add(Current.Text);
                    if (ofAnEnum && TextAt(_at - 1) != "*" || _enums.Contains(named.Name)) _enums.Add(Current.Text);
                    if (tag is not null && _structs.TryGetValue(tag, out var fields)) _structs[Current.Text] = fields;
                    if (!ofAnEnum && TextAt(_at - 1) != "*") NamesANumber(Current.Text, named);
                }

                _at++;
            }

            Eat(";");
            return;
        }

        if (ReadClass() is not null)
        {
            SkipTo(";");
            return;
        }

        // An enum on its own; one that a variable or what a function gives back is of - enum Kind next(enum Kind kind) - is read as its type.
        if (Is("enum"))
        {
            var mark = _at;
            TypeName(out _);
            if (Eat(";")) return;
            _at = mark;
        }

        // A constructor or destructor written outside its class has no type of its own: Tree234::~Tree234() { ... },
        // Counter::Counter(int start) : count(start) { ... }. Read as a type, the rest of the file up to the end of
        // its namespace was skipped, with every method written there.
        if (cpp && ClassItIsMadeFor() is { } made)
        {
            var className = made.Class;
            _at = made.At;
            Eat("~");
            var specialToken = Current;
            var specialName = Take().Text;
            if (Is("("))
            {
                var parameters = Parameters();
                AfterItsParameters(CType.Unknown);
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
        if (!StartsType() && !(cpp && Is("operator")))
        {
            if (!ReadWithoutAType()) SkipDeclaration();
            return;
        }

        var type = TypeName(out var structTag);
        if (structTag is not null) ReadStructBody(structTag);

        while (!AtEnd && Reading())
        {
            var stars = Stars();
            if (cpp) Eat("&&");
            if (Is(";"))
            {
                _at++;
                return;
            }

            var nameToken = Current;
            string? memberOf = owner;

            // int (*compare)(const void *, const void *) = by_size; and int (*rows)[3];
            if (FunctionPointer() && Current.Kind == CTokenKind.Identifier)
            {
                var pointed = Take();

                // int (*chosen(int which))(int, int) { ... } is a function that gives back a pointer to one.
                if (Is("("))
                {
                    var handed = Parameters();
                    if (Eat(")") && Is("(")) SkipGroup();
                    if (Is("{")) ReadFunction(pointed, pointed.Text, owner, type with { Pointers = stars + 1 }, handed);
                    else SkipDeclaration();
                    return;
                }

                _scopes[0][pointed.Text] = type with { Pointers = stars + 1 };
                SkipDeclaration();
                return;
            }

            if (Current.Kind is not (CTokenKind.Identifier or CTokenKind.Keyword))
            {
                SkipDeclaration();
                return;
            }

            var name = Take().Text;
            if (cpp && name == "operator") name = OperatorName();

            // C++ writes a method outside its class as void Counter::add(int n), and T Stack<T>::pop() where the class is a template.
            // One made for a type alone is written int largest<int>(int one, int other).
            while (cpp)
            {
                if (Is("<") && PastAngles(_at) is var past && TextAt(past) is "::" or "(") _at = past;
                if (!Is("::")) break;
                _at++;
                memberOf = name;
                name = Current.Kind is CTokenKind.Identifier or CTokenKind.Keyword ? Take().Text : name;
                if (name == "operator") name = OperatorName();
            }

            // std::vector<int> table(1000, -1); is a variable outside every function, and no function that takes 1000.
            if (cpp && Is("(") && HoldsValues())
            {
                _scopes[0][name] = type with { Pointers = stars };
                Arguments();
                if (Eat(",")) continue;

                SkipTo(";");
                return;
            }

            if (Is("("))
            {
                var parameters = Parameters();
                var returns = AfterItsParameters(type with { Pointers = stars });
                if (cpp) SkipInitialiserList();

                if (Is("{"))
                {
                    ReadFunction(nameToken, name, memberOf, returns, parameters);
                    return;
                }

                SkipDeclaration();
                return;
            }

            var dimensions = Dimensions();
            var variable = type with { Pointers = stars, Dimensions = dimensions };
            _scopes[0][name] = variable;

            if (Eat("=")) Initialiser(variable, Span(nameToken));
            if (Eat(",")) continue;

            SkipDeclaration();
            return;
        }
    }

    /// <summary>C++'s [[nodiscard]] and its like, which say nothing of what the code does.</summary>
    private void SkipAttributes()
    {
        while (Is("[") && IsAhead(1, "[")) SkipGroup();
    }

    /// <summary>
    /// The names before a type that a header's macro stands for, in how a function is kept or shared: API int size(void), INLINE node_t *next(...).
    /// Two names before a declared one, or one before a type's own words, is more than a type has.
    /// </summary>
    private void SkipMacrosBeforeAType()
    {
        while (Current.Kind == CTokenKind.Identifier && !IsComplex() && IsAMacroBeforeAType()) _at++;
    }

    private bool IsAMacroBeforeAType()
    {
        // Node const *next is a type with its const after it; API const Node *next(...) is one with a macro before it.
        var ahead = 1;
        while (IsAhead(ahead, "const") || IsAhead(ahead, "volatile")) ahead++;
        if (At(ahead) is { Kind: CTokenKind.Keyword } word && TypeWords.Contains(word.Text)) return true;
        if (At(ahead)?.Kind != CTokenKind.Identifier) return false;

        ahead++;
        while (IsAhead(ahead, "*") || IsAhead(ahead, "const")) ahead++;
        return At(ahead) is { Kind: CTokenKind.Identifier } or { Kind: CTokenKind.Keyword, Text: not "const" } && !IsAhead(ahead, "operator");
    }

    /// <summary>
    /// A function with no type written before it, which C before 1999 takes for one giving back an int - main() { ... } - or that a macro
    /// begins: TEST(Stack, Pops) { ... }, named by how it is written. False, having moved past nothing, where there is none.
    /// </summary>
    private bool ReadWithoutAType()
    {
        if (Current.Kind != CTokenKind.Identifier || !IsAhead(1, "(")) return false;

        var mark = _at;
        _at++;
        SkipGroup();
        var opens = Is("{");
        var written = string.Concat(tokens.Skip(mark).Take(_at - mark).Select(token => token.Text == "," ? ", " : token.Text));
        _at = mark;
        if (!opens) return false;

        var nameToken = Take();
        var isAMacro = nameToken.Text.All(letter => char.IsUpper(letter) || char.IsDigit(letter) || letter == '_') && !IsAhead(1, ")");
        if (isAMacro)
        {
            SkipGroup();
            ReadFunction(nameToken, written, null, CType.Unknown, []);
            return true;
        }

        var parameters = Parameters();
        ReadFunction(nameToken, nameToken.Text, null, new CType("int", 0, []), parameters);
        return true;
    }

    /// <summary>
    /// Past a declaration that is not read, to its end: a semicolon, or the brace that closes what it holds. Going on to the next semicolon
    /// ended inside the function that came next, and everything after it was lost. Code passed over is said to be.
    /// </summary>
    private void SkipDeclaration()
    {
        var start = Current;
        while (!AtEnd && !Is("}"))
        {
            if (Eat(";")) return;
            if (Is("(") || Is("["))
            {
                SkipGroup();
                continue;
            }

            if (Is("{"))
            {
                var opening = _at;
                SkipGroup();
                if (tokens.Skip(opening).Take(_at - opening).Any(token => token is { Kind: CTokenKind.Punctuator, Text: ";" }))
                {
                    PassedOver.Add($"line {start.Line}: Axiom cannot read what is declared here");
                    _functions.Add(new IrFunction(From(start), $"the code from line {start.Line}", null, [], IrType.Unknown, [NotRead(Span(start), opening)]));
                }
                if (!Is(";") && !Is(",") && !Is("=")) return;
                continue;
            }

            _at++;
        }
    }

    /// <summary>The words between a function's parameters and its body, and the type it gives back: the one after a -> where C++ has one there.</summary>
    private CType AfterItsParameters(CType returns)
    {
        while (!AtEnd)
        {
            if (Current.Kind == CTokenKind.Keyword && Ignored.Contains(Current.Text) || cpp && (Is("&") || Is("&&") || Is("throw")))
            {
                _at++;
                if (Is("(") && TextAt(_at - 1) is "noexcept" or "throw") SkipGroup();
            }
            else if (cpp && Eat("->"))
            {
                var type = TypeName(out _);
                returns = type with { Pointers = Stars() };
            }
            else
            {
                break;
            }
        }

        return returns;
    }

    /// <summary>
    /// The class that a constructor or destructor written outside it is of, and the place of its name: Tree234::~Tree234() and
    /// Stack&lt;T&gt;::Stack(int room). Null where something else is declared.
    /// </summary>
    private (string Class, int At)? ClassItIsMadeFor()
    {
        string? last = null;
        for (var at = _at; TokenAt(at) is { } token; at++)
        {
            if (last is not null && (token.Text == "~" || token.Text == last && TextAt(at + 1) == "(")) return (last, at);
            if (token.Kind != CTokenKind.Identifier) return null;

            last = token.Text;
            at++;
            if (TextAt(at) == "<" && PastAngles(at) is var past && past > at) at = past;
            if (TextAt(at) != "::") return null;
        }

        return null;
    }

    /// <summary>
    /// A struct, union or class with its name, from the word to the brace that closes it, or the semicolon of one only named. Null, having moved
    /// past nothing, where the word only says what a variable is: struct node *head.
    /// </summary>
    private CType? ReadClass()
    {
        if (!(Is("struct") || Is("union") || Is("class")) || At(1)?.Kind != CTokenKind.Identifier) return null;

        var past = PastItsNamespaces(_at + 1);
        while (TextAt(past) == "final") past++;
        if (TextAt(past) is not ("{" or ";") && !(cpp && TextAt(past) == ":")) return null;

        var isClass = Is("class");
        _at++;
        var nameToken = Current;
        var name = Take().Text;
        _typedefs.Add(name);
        _at = past;

        var type = new CType(name, 0, []);
        if (Is(";")) return type;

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
        return type;
    }

    /// <summary>
    /// Whether the name a statement starts with is used there, though a type is called the same or it is reached through one: init(),
    /// Tree&lt;X&gt;::init(), Tree&lt;X&gt;::nodes[0] = 1. What a type declares comes after it: Tree&lt;X&gt;::Node *first, Node (*make)(int).
    /// </summary>
    private bool IsUsed()
    {
        if (Current.Kind != CTokenKind.Identifier) return false;

        var past = PastItsNamespaces(_at);
        if (past == _at + 1) return TextAt(past) == "(";
        return TokenAt(past) is { Kind: CTokenKind.Punctuator, Text: var next } && next is not ("*" or "&" or "&&") && !(next == "(" && TextAt(past + 1) == "*");
    }

    /// <summary>Whether the brackets here hold what a variable is made from, and not the parameters of a function: a number, a text, a call, another variable.</summary>
    private bool HoldsValues()
    {
        if (At(1) is not { } first) return false;
        if (first.Kind is CTokenKind.Number or CTokenKind.Text or CTokenKind.Character) return true;
        if (first.Kind == CTokenKind.Punctuator) return first.Text is "{" or "-" or "+" or "!" or "~" or "[" or "&" or "*";
        if (first.Kind == CTokenKind.Keyword) return first.Text is "new" or "true" or "false" or "nullptr" or "NULL" or "sizeof" or "static_cast";
        if (IsVariable(first.Text)) return true;

        var past = PastItsNamespaces(_at + 1);
        return TextAt(past) is "." or "->" or "+" or "-" or "/" or "%" || TextAt(past) == "(" && TextAt(past + 1) is not ("*" or "&");
    }

    /// <summary>The place past a name, with the namespaces and the template's arguments it is written with: std::vector&lt;int&gt;.</summary>
    private int PastItsNamespaces(int name)
    {
        var at = name + 1;
        while (cpp)
        {
            if (TextAt(at) == "<" && PastAngles(at) is var after && after > at) at = after;
            else if (TextAt(at) == "::" && TokenAt(at + 1)?.Kind == CTokenKind.Identifier) at += 2;
            else break;
        }

        return at;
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
            // What is in brackets of its own is not compared with what is around it: template <int N, bool Large = (N > 9)>.
            if (Is("("))
            {
                SkipGroup();
                continue;
            }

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

            if (Is("template"))
            {
                _at++;
                SkipAngles();
                continue;
            }

            SkipAttributes();
            if (Is("using") || Is("typedef"))
            {
                Declaration(owner: null);
                continue;
            }

            // A class inside a class is one of its own, and what is declared after its brace is the outer one's.
            var inside = ReadClass();
            if (inside is null && !StartsType() && !Is("operator") && Current.Kind != CTokenKind.Identifier)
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
            string? unnamed = null;
            var type = inside ?? (isSpecial ? new CType("void", 0, []) : TypeName(out unnamed));
            if (isSpecial) Eat("~");
            if (unnamed is not null)
            {
                // union { int whole; float real; }; - the fields of one with no name are asked of what it is in.
                ReadStructBody(unnamed);
                if (Is(";") && _structs.TryGetValue(unnamed, out var ownFields)) fields.AddRange(ownFields);
            }

            while (!Is(";") && !AtEnd && Reading())
            {
                var stars = Stars();
                if (cpp) Eat("&&");
                if (FunctionPointer() && Current.Kind == CTokenKind.Identifier)
                {
                    var held = Take();
                    fields.Add(new IrField(From(held), held.Text, IrType.Named("func"), null, false));
                    SkipTo(";", keep: true);
                    break;
                }

                if (Current.Kind is not (CTokenKind.Identifier or CTokenKind.Keyword)) break;

                var memberToken = Current;
                var memberName = Take().Text;
                if (cpp && memberName == "operator") memberName = OperatorName();

                if (Is("("))
                {
                    var parameters = Parameters();
                    var returns = AfterItsParameters(type with { Pointers = stars });
                    if (Eat("=")) _at++; // = 0 for a pure virtual method
                    SkipInitialiserList();

                    if (Is("{"))
                    {
                        var method = ReadFunction(memberToken, memberName, name, returns, parameters, add: false);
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
                if (Eat(":")) Conditional(); // how many bits it has: unsigned open : 1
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
        if (NamesTheOutermost())
        {
            _at++;
            var isAType = StartsType();
            _at--;
            return isAType;
        }

        if (Current.Kind != CTokenKind.Identifier) return false;

        // A variable is what its name means as long as it lasts, whatever type is called the same: struct box *box = NULL; box = &one;
        if (IsVariable(Current.Text)) return false;

        // Nor is one a type where it is given a value, a variable that a macro of a header's declares: passwd = copy(name);
        if (At(1) is { Kind: CTokenKind.Punctuator, Text: "." or "->" or "++" or "--" or "+=" or "-=" } || !cpp && IsAhead(1, "=")) return false;
        if (_typedefs.Contains(Current.Text)) return true;

        // A name followed by another name, a star or a reference is a type: MyType value, MyType *p - and in C++, one
        // followed by an operator it overloads: Ratio operator*(const Ratio &a, const Ratio &b).
        return At(1) is { Kind: CTokenKind.Identifier } || IsComplex() && At(1) is { Kind: CTokenKind.Keyword } || IsAhead(1, "*") && At(2)?.Kind == CTokenKind.Identifier ||
               cpp && (At(1) is { Kind: CTokenKind.Keyword, Text: "operator" } || StartsCppType());
    }

    /// <summary>C's word for a number with an imaginary part, written before or after the type of its parts: double complex.</summary>
    private bool IsComplex() => !cpp && Current is { Kind: CTokenKind.Identifier, Text: "complex" or "_Complex" };

    /// <summary>Whether the :: here has nothing before it and a name after it, which is then the one outside every namespace: ::tolower.</summary>
    private bool NamesTheOutermost() => cpp && Is("::") && At(1)?.Kind == CTokenKind.Identifier;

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
        return TokenAt(at) is { Kind: CTokenKind.Identifier } && (TextAt(at + 1) is ";" or "=" or "{" or "(" or "," or "[" or ":" or "::" || TextAt(PastItsNamespaces(at)) == "(") ||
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
        var brackets = 0;
        for (var at = open; at < tokens.Count; at++)
        {
            switch (TextAt(at))
            {
                case "(":
                    brackets++;
                    break;
                case ")":
                    if (--brackets < 0) return open;
                    break;
                case "<" or ">" or ">>" when brackets > 0:
                    break;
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

            if (Is("enum"))
            {
                words.Add(Enum());
                continue;
            }

            if (Current.Kind == CTokenKind.Keyword && TypeWords.Contains(Current.Text))
            {
                words.Add(Take().Text);
                if (words[^1] == "decltype" && Is("(")) SkipGroup();
                continue;
            }

            if (words.Count == 0 && NamesTheOutermost()) _at++;
            // double complex root; - whose complex a header of C's stands for.
            if (IsComplex() && words.Count > 0 && words[^1] is "double" or "float" or "long")
            {
                words.Add(Take().Text);
                continue;
            }

            if (Current.Kind == CTokenKind.Identifier && words.Count == 0)
            {
                // static PER_THREAD count_t made = 0; where a header's macro says how it is kept.
                SkipMacrosBeforeAType();
                if (Current.Kind != CTokenKind.Identifier) continue;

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

        return new CType(words is [var only] && _enums.Contains(only) ? "int" : Named(words), 0, []);
    }

    /// <summary>An enum named or written out where a type is, and the name of the type it is: a whole number's, but for C++'s enum class.</summary>
    private string Enum()
    {
        _at++;
        var isApart = cpp && (Eat("class") || Eat("struct"));
        var name = Current.Kind == CTokenKind.Identifier ? Take().Text : null;
        if (name is not null) _typedefs.Add(name);
        if (name is not null && !isApart) _enums.Add(name);

        // enum Kind : unsigned char { ... } says what its values are kept in.
        if (Is(":"))
            while (!Is("{") && !Is(";") && !AtEnd) _at++;

        if (Is("{")) Enumerators(areNamesOfTheirOwn: !isApart);
        return isApart && name is not null ? name : "int";
    }

    /// <summary>
    /// The names in an enum's braces - { SMALL, LARGE = 1 &lt;&lt; 2, WIDE } - each with its whole number: the one given, or one more than the
    /// name before. Where one cannot be worked out, it and those counted on from it stay names whose value is not known.
    /// </summary>
    /// <param name="areNamesOfTheirOwn">False for C++'s enum class, whose names are only known as Kind::Small.</param>
    private void Enumerators(bool areNamesOfTheirOwn)
    {
        Expect("{");
        long? next = 0;
        while (!Is("}") && !AtEnd)
        {
            if (Current.Kind != CTokenKind.Identifier)
            {
                _at++;
                continue;
            }

            var name = Take().Text;
            if (Eat("=")) next = WholeNumber(Assignment());
            if (areNamesOfTheirOwn)
            {
                if (next is { } value) _constants[name] = value;
                else _constants.Remove(name);
            }

            next++;
            while (!Is(",") && !Is("}") && !AtEnd) _at++;
        }

        Expect("}");
    }

    /// <summary>The whole number an expression of whole numbers is, or null where it is not one, or is past what an int holds.</summary>
    private static long? WholeNumber(Expr expression)
    {
        long? value = expression switch
        {
            Literal { Kind: LiteralKind.Integer, Value: long whole } => whole,
            Cast { Type.Name: "int" or "long", Value: var converted } => WholeNumber(converted),
            Unary { Operator: UnaryOperator.Negate, Operand: var negated } => -WholeNumber(negated),
            Unary { Operator: UnaryOperator.BitNot, Operand: var turned } => ~WholeNumber(turned),
            Binary { Left: var left, Right: var right } binary when WholeNumber(left) is { } a && WholeNumber(right) is { } b => binary.Operator switch
            {
                BinaryOperator.Add => a + b,
                BinaryOperator.Subtract => a - b,
                BinaryOperator.Multiply => a * b,
                BinaryOperator.Divide when b != 0 => a / b,
                BinaryOperator.Modulo when b != 0 => a % b,
                BinaryOperator.ShiftLeft when b is >= 0 and < 31 && a >= 0 => a << (int)b,
                BinaryOperator.ShiftRight when b is >= 0 and < 31 && a >= 0 => a >> (int)b,
                BinaryOperator.BitOr => a | b,
                BinaryOperator.BitAnd => a & b,
                BinaryOperator.BitXor => a ^ b,
                _ => null,
            },
            _ => null,
        };

        return value is >= int.MinValue and <= uint.MaxValue ? value : null;
    }

    /// <summary>What the IR calls a C type, so its range and kind are known: unsigned char is a byte, size_t a large whole number.</summary>
    /// <remarks>Word by word: Point has int in it, and double_linked_list double, and neither is a number.</remarks>
    private string Named(IReadOnlyList<string> words)
    {
        if (words.Count == 0) return "?";
        if (words.Count > 1 && words.Any(word => word is "complex" or "_Complex")) return "complex";

        var unsigned = words.Contains("unsigned");
        if (words.Contains("double")) return "double";
        if (words.Contains("float")) return "float";
        if (words.Contains("bool") || words.Contains("_Bool")) return "bool";
        if (words.Contains("char")) return unsigned ? "byte" : "sbyte";
        if (words.Contains("short")) return unsigned ? "ushort" : "short";
        if (words.Contains("long")) return unsigned ? "ulong" : "long";
        if (words.Contains("int") || words[^1] is "unsigned" or "signed") return unsigned ? "uint" : "int";

        var name = words[^1];
        return _numberTypes.GetValueOrDefault(name) ?? name switch
        {
            "int8_t" or "int_least8_t" => "sbyte",
            "uint8_t" or "uint_least8_t" or "char8_t" => "byte",
            "int16_t" or "int_least16_t" => "short",
            "uint16_t" or "uint_least16_t" or "char16_t" => "ushort",
            "int32_t" or "int_least32_t" => "int",
            "uint32_t" or "uint_least32_t" or "char32_t" => "uint",
            "ssize_t" or "ptrdiff_t" or "int64_t" or "int_least64_t" or "intptr_t" or "intmax_t" or "__int64" => "long",
            "size_t" or "uintptr_t" or "uint64_t" or "uint_least64_t" or "uintmax_t" => "ulong",
            "string" or "wstring" => "string",
            "vector" or "list" or "deque" or "array" => "list",
            "map" or "unordered_map" => "dict",
            "set" or "unordered_set" => "set",
            _ => name,
        };
    }

    /// <summary>The number types a program gives names of its own - typedef unsigned int uint, using ll = long long - with what the IR calls each.</summary>
    private readonly Dictionary<string, string> _numberTypes = new(StringComparer.Ordinal);

    /// <summary>Notes that a name stands for a type, when that is a number.</summary>
    private void NamesANumber(string name, CType type)
    {
        if (type.Name is "double" or "float" or "bool" or "sbyte" or "byte" or "short" or "ushort" or "int" or "uint" or "long" or "ulong") _numberTypes[name] = type.Name;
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
            SkipAttributes();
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
            // Whatever the type is called, the && after one is a reference: AdjList&& edges.
            if (cpp) Eat("&&");

            // The name of an array handed on whole is in brackets of its own: T (&items)[Size], int (*rows)[3].
            var isInBrackets = FunctionPointer();
            if (isInBrackets) stars++;
            else if (cpp && Is("(") && IsAhead(1, "&"))
            {
                isInBrackets = true;
                _at += 2;
            }

            var byReference = cpp && ReadSince(mark, ReferenceMark) && !(ReadSince(mark, ConstWord) && !ReadSince(mark, PointerMark));
            string? name = null;

            if (Current.Kind is CTokenKind.Identifier) name = Take().Text;
            if (stars > 0 && Is(")") && IsAhead(1, "(")) SkipBalanced();
            else if (isInBrackets && Is(")") && IsAhead(1, "[")) _at++;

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
            _setUnseen.Clear();
            _readUnseen.Clear();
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

        var isOutermost = _scopes.Count == 2;
        var (opening, readBefore) = (_at, _functions.Count);
        var body = Block();
        if (isOutermost && Problem is { } problem)
        {
            Problem = null;
            PassedOver.Add($"{problem}, so what {name} does was not followed");
            _functions.RemoveRange(readBefore, _functions.Count - readBefore);
            (_at, _depth) = (opening, 0);
            SkipGroup();
            body = [NotRead(Span(start), opening)];
        }

        if (isOutermost) NoteWhatIsLeftOut(start.Line, Before.EndLine);

        (_owner, _function, _hasGoto) = (outerOwner, outerFunction, outerGoto);
        LeaveScope();

        var function = new IrFunction(From(start), name, owner, parameters, returns.Ir, body)
        {
            IsStatic = owner is null, EnclosedBy = enclosedBy, AddressTaken = AddressesTaken(body), SetUnseen = [.. _setUnseen],
            ReadUnseen = [.. _taken.Where(variable => _readUnseen.Contains(variable.TrimEnd('\'')))],
        };
        if (add) _functions.Add(function);
        return function;
    }

    /// <summary>What a stretch of code that could not be read, from its opening bracket to here, may do: change every name written in it.</summary>
    private OpaqueStmt NotRead(SourceSpan span, int opening)
    {
        var names = tokens.Skip(opening).Take(_at - opening).Where(token => token.Kind == CTokenKind.Identifier).Select(token => token.Text).Distinct(StringComparer.Ordinal).ToList();
        return new OpaqueStmt(span, "code that was not read", names, [.. names.Select(name => new Name(span, name))]);
    }

    /// <summary>
    /// What the ways through an #if that are not read do to the function they are in. Built another way it is them that run, so what they
    /// read is read, and what they give a value has one that is not known.
    /// </summary>
    private void NoteWhatIsLeftOut(int firstLine, int lastLine)
    {
        // What is read only because no other way is known sets nothing for sure: two such ways written one after the other never both run.
        foreach (var code in assumed.Where(code => code[0].Line >= firstLine && code[^1].Line <= lastLine))
        {
            var given = _taken.Where(variable => macros.OfCode(code).SetsUnseen.Contains(variable.TrimEnd('\''))).ToList();
            _setUnseen.UnionWith(given);
            _readUnseen.UnionWith(given.Select(variable => variable.TrimEnd('\'')));
        }

        foreach (var code in leftOut.Where(code => code[0].Line >= firstLine && code[^1].Line <= lastLine))
        {
            var effect = macros.OfCode(code);
            _readUnseen.UnionWith(effect.ReadsUnseen);
            _setUnseen.UnionWith(_taken.Where(variable => effect.SetsUnseen.Contains(variable.TrimEnd('\''))));
        }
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

    /// <summary>Whether the body that starts here jumps with goto, so that its labels are places a jump may arrive at.</summary>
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
            else if (tokens[i].Kind == CTokenKind.Keyword && tokens[i].Text == "goto" || tokens[i].Kind == CTokenKind.Identifier && macros.Defines(tokens[i].Text) && macros.Of(tokens[i].Text) is { GoesTo.Count: > 0 })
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
        SkipAttributes();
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
                return InScope(() =>
                {
                    Expect("(");
                    var (each, test) = Condition();
                    Expect(")");

                    // while (Node *at = next()) gives at its value again before every pass, and goes on only where it is something.
                    if (each.Count == 0) return [new While(span, test, Loop(), [])];
                    return [new While(span, new Literal(span, LiteralKind.Boolean, true),
                        [.. each, new If(span, new Unary(test.Span, UnaryOperator.Not, test), [new Break(span, null)], []), .. Loop()], [])];
                });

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
                return InScope(() => SwitchStatement(span).ToList());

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
                var goesTo = Return.AnyLabel;
                if (Current.Kind == CTokenKind.Identifier) goesTo = Take().Text;
                else if (!Is(";")) Expression();
                Eat(";");
                return [new Return(span, null) { GoesTo = goesTo }];

            // A type given a name inside a function, which is no line that runs.
            case "typedef":
            case "using" when cpp:
                Declaration(owner: null);
                return [];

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
            List<Stmt> forgets = _hasGoto ? [new OpaqueStmt(span, "goto target", _scopes.SelectMany(s => s.Keys).Distinct().ToList(), []) { Label = start.Text }] : [];
            return [.. forgets, new Labeled(span, start.Text, Statement().ToList())];
        }

        if (StartsType() && !IsUsed()) return LocalDeclaration(span);

        var expression = BeginsWithAMacro() ? Postfix() : Expression();
        var ended = Eat(";");
        if (expression is Call { Callee: Name } used && (used.IsAMacro || !ended)) return AfterUsing(used, start, ended);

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

        return [new Evaluate(From(start), expression), .. TypedInto(expression)];
    }

    /// <summary>Whether a macro that begins a loop or a condition is used here, after which the statement it goes on with follows.</summary>
    private bool BeginsWithAMacro() => Current.Kind == CTokenKind.Identifier && !IsVariable(Current.Text) && EffectOf(Current.Text) is { Begins: not MacroBegins.Nothing };

    /// <summary>
    /// A macro used as a statement, and what it can do beside setting what it is given: leave the function or the loop, or go round the
    /// statement after it - #define EACH(i, n) for (i = 0; i &lt; n; i++), used as EACH(i, 3) total += i;.
    /// </summary>
    private IEnumerable<Stmt> AfterUsing(Call used, CToken start, bool ended)
    {
        var span = Span(start);
        var effect = used.IsAMacro ? EffectOf(((Name)used.Callee).Identifier) : null;
        if (effect?.Begins == MacroBegins.ACondition)
        {
            var then = ended ? [] : Block();
            return [new If(span, used, then, Eat("else") ? Block() : [])];
        }

        if (!ended && (effect?.Begins == MacroBegins.ALoop || effect is null or { Leaves: true } && !macros.Defines(((Name)used.Callee).Identifier) && GoesOnWithAStatement(start)))
            return [new While(span, used, Loop(), [])];

        List<Stmt> after = [new Evaluate(used.Span, used)];
        if (effect is null) return after;

        // CHECK(p != NULL) may leave where p is NULL, so what is known of p before it need not hold after it.
        if (effect.Leaves)
        {
            after.Add(new OpaqueStmt(span, "a macro", used.Arguments.SelectMany(argument => IrWalk.Names(argument.Value)).Distinct(StringComparer.Ordinal).ToList(), []));
            foreach (var label in effect.GoesTo) after.Add(new If(span, Opaque.Of(span, "whether a macro leaves"), [new Return(span, null) { GoesTo = label }], []));
            after.Add(new If(span, Opaque.Of(span, "whether a macro leaves"), [new Throw(span, new NewObject(span, IrType.Named("exit"), []))], []));
        }

        if (effect.Breaks && _breaks.Count > 0) after.Add(new If(span, Opaque.Of(span, "whether a macro leaves"), [new Break(span, _breaks[^1])], []));
        return after;
    }

    /// <summary>
    /// Whether what follows a call with no semicolon after it is a statement it goes on with, as for (…) does. Only a macro is written so,
    /// and one that is a statement by itself can be too: its next line starts where it does.
    /// </summary>
    private bool GoesOnWithAStatement(CToken start) => !Is("}") && !AtEnd && !StartsType() && (Is("{") || Current.Line == Before.EndLine || Current.Column > start.Column);

    private CToken Before => tokens[Math.Max(0, _at - 1)];

    /// <summary>What a name does as a macro; null for the name of a variable, or of a function.</summary>
    private MacroEffect? EffectOf(string name) =>
        macros.Defines(name) || !(_functionsInCapitals ??= FunctionsInCapitals()).Contains(name) ? macros.Of(name) : null;

    private HashSet<string> FunctionsInCapitals()
    {
        var found = new HashSet<string>(StringComparer.Ordinal);
        for (var at = 1; at + 1 < tokens.Count; at++)
        {
            if (tokens[at].Kind != CTokenKind.Identifier || tokens[at + 1].Text != "(" || tokens[at].Text.Any(char.IsAsciiLetterLower)) continue;

            // int GCD(int one, int other): a type stands before it. Before one that is used stands a sign, or a word such as return.
            var before = at - 1;
            while (before > 0 && tokens[before].Text is "*" or "&") before--;
            var isDeclared = tokens[before].Kind == CTokenKind.Identifier || tokens[before].Kind == CTokenKind.Keyword && TypeWords.Contains(tokens[before].Text);
            if (isDeclared && (before == at - 1 || BodyFollows(at + 1))) found.Add(tokens[at].Text);
        }

        return found;
    }

    private bool BodyFollows(int opening)
    {
        var depth = 0;
        for (var at = opening; at + 1 < tokens.Count; at++)
        {
            if (tokens[at].Text == "(") depth++;
            else if (tokens[at].Text == ")" && --depth == 0) return tokens[at + 1].Text == "{";
        }

        return false;
    }

    /// <summary>A macro used as a call, with what it sets written as set by it; or the call, where it is one.</summary>
    private Expr Used(SourceSpan span, Expr called, List<Argument> arguments)
    {
        if (called is not Name { Identifier: var name } || IsVariable(name) || EffectOf(name) is not { } effect) return new Call(span, called, arguments);

        _setUnseen.UnionWith(effect.SetsUnseen.Where(IsVariable).Select(Resolve));
        _readUnseen.UnionWith(effect.ReadsUnseen);
        var given = arguments.Select((argument, at) => effect.Sets.Contains(at) && CanBeSet(argument.Value) ? argument with { Value = CppReferenceArguments.SetByTheCall(argument.Value) } : argument);
        return new Call(span, called, [.. given]) { IsAMacro = true, Chooses = arguments.Count == 2 ? effect.Chooses : null };
    }

    /// <summary>Whether a macro can give what it is handed another value: not an array, a type, or what is no variable.</summary>
    private bool CanBeSet(Expr given) =>
        CppReferenceArguments.Changeable(given, new HashSet<string>()) && (given is not Name { Identifier: var name } || IsVariable(name.TrimEnd('\'')) && !IsAnArray(name));

    private bool IsAnArray(string irName)
    {
        for (var at = _scopes.Count - 1; at >= 0; at--)
            if (_scopes[at].TryGetValue(irName.TrimEnd('\''), out var type)) return type.Dimensions.Count > 0;
        return false;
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
                // The rest of a function pointer's shape - ) (int, char *) - says nothing about the variable itself; of several it is a table.
                var places = Dimensions();
                Expect(")");
                if (Is("(")) SkipGroup();
                else Dimensions();
                var pointer = type with { Pointers = stars, Dimensions = places };
                var held = Declare(nameToken.Text, pointer);
                var chosen = Eat("=") ? Initialiser(pointer, Span(nameToken)) : null;
                statements.Add(new Declare(From(nameToken), held, places.Count > 0 ? pointer.Ir : IrType.Named("func"), chosen) { Lifetime = declared });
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
                initial = new NewObject(From(nameToken), IrType.Named("array"), dimensions[0] is { } size ? [new Argument(null, size)] : []) { OnlyMakesRoom = true };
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
            var byReference = ReadSince(save, ReferenceMark);
            if (Current.Kind == CTokenKind.Identifier && IsAhead(1, ":"))
            {
                var item = Take();
                var name = Declare(item.Text, CType.Unknown);
                _at++;
                var items = Expression();
                Expect(")");
                return [new ForEach(span, new Name(Span(item), name), items, Loop(), []) { ByReference = byReference }];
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
                    return [new ForEach(span, new CollectionLiteral(From(start), CollectionKind.Tuple, parts), items, Loop(), []) { ByReference = byReference }];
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
        var (setup, subject) = Condition();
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
            return [.. setup, new Switch(span, subject, cases)];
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

    /// <summary>The type a whole number written with a u after it has: 2u is an unsigned int and 2ull an unsigned long long.</summary>
    private static string? TypeWithoutASign(string written, long whole)
    {
        var suffix = written[written.AsSpan().TrimEnd("uUlL").Length..].ToLowerInvariant();
        return !suffix.Contains('u') ? null : suffix.Contains('l') || whole > uint.MaxValue ? "ulong" : "uint";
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

    /// <summary>
    /// What scanf("%d %lf", &amp;many, &amp;price); gives the variables it is handed: the numbers typed. Where scanf's answer is asked after as well,
    /// what it could not read keeps the value it had, so nothing is said of the variables there.
    /// </summary>
    private IEnumerable<Stmt> TypedInto(Expr expression)
    {
        if (expression is not Call { Callee: Name { Identifier: "scanf" or "scanf_s" } or Member { Target: Name { Identifier: "std" }, MemberName: "scanf" } } read) yield break;

        foreach (var given in read.Arguments.Skip(1))
        {
            if (given.Value is not Opaque { What: "address of", Parts: [Name { Identifier: var name } variable] }) continue;
            if (Known(name) is not { Pointers: 0, Dimensions.Count: 0 } type || type.Name.Split(' ').Contains("char")) continue;
            if (TypedKind(type.Name) is { } typed and not "typed text") yield return new Assign(read.Span, variable, Opaque.Of(read.Span, typed));
        }
    }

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
                if (Is("(")) SkipGroup(); // where to make it: new (buffer) Item
                var made = TypeName(out _);
                Stars();
                if (Is("["))
                {
                    _at++;
                    var size = Is("]") ? null : Expression();
                    Expect("]");
                    Dimensions(); // new int[rows][3]
                    if (Is("(") || Is("{")) SkipGroup(); // the values it starts with: new int[count]()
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
            var dimensions = Dimensions();
            var shaped = !Is(")") || dimensions.Count > 0;
            while (!Is(")") && !AtEnd && Reading())
            {
                // The brackets of a shape have brackets of their own: (int (*)(const void *, const void *)) compare.
                if (Is("(") || Is("[")) SkipGroup();
                else _at++;
            }

            Expect(")");

            // (struct Point){1, 2} and (int[]){3, 5} make a value where it is written, which is no cast.
            if (Is("{")) return Following(Initialiser(type with { Pointers = stars, Dimensions = dimensions }, Span(start)), start);
            var value = Unary();
            return stars > 0 || shaped ? Opaque.Of(From(start), "a pointer", value) : new Cast(From(start), type.Ir, value);
        }

        return Postfix();
    }

    /// <summary>
    /// Whether the bracket here holds a type, which makes what follows a cast rather than a value in brackets. A name the file does not
    /// say is a type is one when it is followed as only a type is: (Node *) has a star with nothing after it, and in (Ratio) value two names
    /// stand beside each other.
    /// </summary>
    private bool IsCastAhead()
    {
        var at = _at + 1;
        if (cpp && TextAt(at) == "::") at++;
        if (at >= tokens.Count) return false;

        var token = tokens[at];
        var past = PastItsNamespaces(at);
        var pastStars = past;
        while (TextAt(pastStars) is "*" or "const") pastStars++;

        var isType = token.Kind == CTokenKind.Keyword && TypeWords.Contains(token.Text) && token.Text is not ("sizeof" or "new" or "delete")
                     || token.Kind == CTokenKind.Identifier &&
                        ((_typedefs.Contains(token.Text) || TypesOfTheLibrary.Contains(tokens[past - 1].Text)) && !IsVariable(token.Text) ||
                         TextAt(pastStars) == ")" && (pastStars > past || !IsVariable(token.Text) && TokenAt(past + 1) is { Kind: CTokenKind.Identifier or CTokenKind.Number }));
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
                           next is { Kind: CTokenKind.Punctuator } && next.Text is "(" or "*" or "&" or "-" or "!" or "~" or "{";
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
            // Point{1, 2}, geometry::Point{1, 2} and std::complex<double>{1} make a value of the type.
            if (cpp && Is("{") && value is Name or Member && MayBeAType(value))
            {
                value = Initialiser(new CType(value is Member { MemberName: var last } ? last : ((Name)value).Identifier, 0, []), From(start));
                continue;
            }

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
                value = Used(From(start), value, arguments);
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
            if (cpp && Is("<") && value is Name or Member && PastTemplateArguments(isInANamespace: value is Member) is { } past)
            {
                var written = string.Join(" ", tokens.Skip(_at + 1).Take(past - _at - 2).Select(token => token.Text));
                _at = past;

                // The largest of which type is what std::numeric_limits<int>::max() turns on.
                if (value is Member { MemberName: NamedLimits.OfAType } limits) value = limits with { MemberName = $"{NamedLimits.OfAType}<{written}>" };
                continue;
            }

            return value;
        }
    }

    /// <summary>Whether the braces after a name hold what a value of that type is made from, as they do after a type, a template and a name in a namespace.</summary>
    private bool MayBeAType(Expr value) =>
        TextAt(_at - 1) is ">" or ">>" || value is Name { Identifier: var name } && _typedefs.Contains(name) && !IsVariable(name) || value is Member && TextAt(_at - 2) == "::";

    /// <summary>
    /// The place past the template arguments that the &lt; here opens: angle brackets closed before any semicolon or brace, holding only
    /// what types are written with, and followed by what nothing can be compared with - the brackets of a call, a ::, or the end of the
    /// value. Null where the &lt; compares.
    /// </summary>
    private int? PastTemplateArguments(bool isInANamespace)
    {
        var past = PastAngles(_at);
        if (past == _at || TextAt(past) is not ("(" or "::" or "{" or ")" or "," or ";" or "}")) return null;

        for (var inside = _at + 1; inside < past - 1; inside++)
        {
            if (TokenAt(inside) is not { } token) return null;
            if (token.Kind is CTokenKind.Identifier or CTokenKind.Keyword or CTokenKind.Number) continue;
            if (token.Text is "::" or "," or "*" or "&" or "<" or ">" or ">>" or "[" or "]" or "...") continue;
            if (token.Text is "(" or ")" && isInANamespace) continue; // std::function<int(int)>
            return null;
        }

        return past;
    }

    /// <summary>The place past a type given to a call where a value would be, as macros can be: va_arg(rest, char *). Null where a value is.</summary>
    private int? PastATypeAlone()
    {
        var at = _at;
        while (TokenAt(at) is { Kind: CTokenKind.Keyword } word && TypeWords.Contains(word.Text)) at++;
        var isInWords = at > _at;
        if (TokenAt(at)?.Kind == CTokenKind.Identifier && (!isInWords || TextAt(at - 1) is "struct" or "union" or "enum" or "const")) at = PastItsNamespaces(at);

        var stars = at;
        while (TextAt(at) is "*" or "const") at++;
        return at > _at && (isInWords || at > stars) && TextAt(at) is "," or ")" ? at : null;
    }

    private List<Argument> Arguments()
    {
        var arguments = new List<Argument>();
        Expect("(");

        while (!Is(")") && !AtEnd && Reading())
        {
            var mark = _at;
            if (PastATypeAlone() is { } past)
            {
                var type = Current;
                _at = past;
                arguments.Add(new Argument(null, Opaque.Of(From(type), "a type")));
            }
            else
            {
                arguments.Add(new Argument(null, Assignment()));
            }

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
                    long whole => new Literal(span, LiteralKind.Integer, whole) { TypeWithoutASign = TypeWithoutASign(start.Text, whole) },
                    double real => new Literal(span, LiteralKind.Real, start.Text.EndsWith('f') || start.Text.EndsWith('F') ? (object)(float)real : real),
                    _ => Opaque.Of(span, "a number"),
                };

            case CTokenKind.Text:
                _at++;
                var text = start.Value as string ?? "";
                var isWrittenOut = true;
                while (Current.Kind is CTokenKind.Text or CTokenKind.Identifier)
                {
                    // A name beside a text is a text as well, which a header's macro stands for - "%" PRIu64 - but for the s of C++'s "abc"s.
                    if (Current.Kind == CTokenKind.Identifier && !(cpp && Before.EndLine == Current.Line && Before.EndColumn == Current.Column)) isWrittenOut = false;
                    text += Take().Value as string ?? "";
                }

                return isWrittenOut ? new Literal(From(start), LiteralKind.Text, text) : Opaque.Of(From(start), "a text");

            case CTokenKind.Character:
                _at++;
                return new Literal(span, LiteralKind.Integer, start.Value is long code ? code : 0L);

            case CTokenKind.Identifier:
                _at++;
                if (!IsVariable(start.Text) && _constants.TryGetValue(start.Text, out var constant)) return new Literal(span, LiteralKind.Integer, constant);
                if (!Is("(") && macros.Defines(start.Text) && !IsVariable(start.Text) && macros.Of(start.Text) is { } standsFor)
                {
                    if (!standsFor.OnlyGivesAValue) return Used(span, new Name(span, start.Text), []);
                    _readUnseen.UnionWith(standsFor.ReadsUnseen);
                }

                // A macro of a header's before a value, in how it is converted: run(path, AS_LIST words).
                if (Current.Kind == CTokenKind.Identifier && !IsVariable(start.Text) && !start.Text.Any(char.IsAsciiLetterLower))
                    return Opaque.Of(From(start), "what a macro makes of a value", Postfix());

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

            // ::count is the one outside the function, whatever the function calls its own.
            case "::" when NamesTheOutermost():
                _at++;
                var outermost = Take().Text;
                return _scopes.Skip(1).Any(scope => scope.ContainsKey(outermost)) ? Opaque.Of(From(start), "a variable of the file's") : new Name(From(start), outermost);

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
