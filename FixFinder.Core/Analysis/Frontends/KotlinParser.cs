using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Frontends;

/// <summary>
/// Reads Kotlin's tokens into a tree. A line's end finishes a statement unless a bracket holds it open or the next line starts with
/// one of the signs that carry on from the line before: a dot, ?., ?:, as, &amp;&amp; and ||. Held against Kotlin's own parser.
/// </summary>
internal sealed partial class KotlinParser(string file, IReadOnlyList<KotlinToken> tokens, int depth = 0, HashSet<string>? mayBeAnything = null)
{
    /// <summary>How deep brackets, blocks and expressions may be nested: past it a file is refused rather than the stack overflowed.</summary>
    private const int DeepestNesting = 200;

    private sealed class CannotRead(int line, string what) : Exception($"line {line}: {what}");

    /// <summary>The words Kotlin keeps to itself, which nothing can be called unless it is written between backquotes.</summary>
    private static readonly HashSet<string> Kept = new(StringComparer.Ordinal)
    {
        "as", "break", "class", "continue", "do", "else", "false", "for", "fun", "if", "in", "interface", "is", "null", "object", "package", "return",
        "super", "this", "throw", "true", "try", "typealias", "typeof", "val", "var", "when", "while",
    };

    private static readonly HashSet<string> WordsBeforeADeclaration = new(StringComparer.Ordinal)
    {
        "public", "private", "protected", "internal", "open", "abstract", "final", "sealed", "const", "lateinit", "override", "inner", "data", "enum",
        "annotation", "value", "inline", "noinline", "crossinline", "tailrec", "operator", "infix", "external", "suspend", "companion", "expect", "actual", "vararg",
    };

    private int _at;
    private int _depth = depth;

    /// <summary>The names that can stand for a type with null in it: those met between &lt; and &gt; before a declaration's own name, and the aliases of such types.</summary>
    private readonly HashSet<string> _mayBeAnything = mayBeAnything ?? new HashSet<string>(StringComparer.Ordinal);

    /// <summary>Whether a bracket is open, inside which a line's end means nothing.</summary>
    private bool _isHeldOpen;

    /// <summary>Whether a { after a call starts a lambda handed to it, and not what the call stands in front of.</summary>
    private bool _takesALambda = true;

    /// <summary>Why the file could not be read, or null when it was.</summary>
    public string? Problem { get; private set; }

    /// <summary>What the file brings in: the whole path, and the name it is given here.</summary>
    public List<(string Path, string Name)> BroughtIn { get; } = [];

    /// <summary>The package the file is in, empty for none.</summary>
    public string Package { get; private set; } = "";

    public IReadOnlyList<KotlinDeclaration> ParseFile()
    {
        try
        {
            var declarations = new List<KotlinDeclaration>();
            Header();
            while (Now.Kind != KotlinTokenKind.End)
            {
                if (!TakeSign(";")) declarations.Add(Declaration(isLocal: false));
            }

            return declarations;
        }
        catch (CannotRead cannot)
        {
            Problem = cannot.Message;
            return [];
        }
    }

    // ---- Tokens ----

    private KotlinToken Now => tokens[_at];

    private KotlinToken Ahead(int by = 1) => tokens[Math.Min(_at + by, tokens.Count - 1)];

    private KotlinToken Before => tokens[Math.Max(_at - 1, 0)];

    private KotlinToken Take() => tokens[_at < tokens.Count - 1 ? _at++ : _at];

    private static bool IsSign(KotlinToken token, string sign) => token.Kind == KotlinTokenKind.Sign && token.Text == sign;

    private bool IsSign(string sign) => IsSign(Now, sign);

    private static bool IsWord(KotlinToken token, string word) => token.Kind == KotlinTokenKind.Name && !token.IsQuoted && token.Text == word;

    private bool IsWord(string word) => IsWord(Now, word);

    private static bool IsName(KotlinToken token) => token.Kind == KotlinTokenKind.Name && (token.IsQuoted || !Kept.Contains(token.Text));

    /// <summary>Whether a line's end comes before this token, with nothing holding the statement open.</summary>
    private bool IsOnANewLine => Now.OnNewLine && !_isHeldOpen;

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

    private KotlinToken NeedName()
    {
        if (!IsName(Now)) throw Unexpected("a name");
        return Take();
    }

    private CannotRead Unexpected(string wanted) =>
        new(Now.Line, Now.Kind == KotlinTokenKind.End ? $"the file ends where Axiom expected {wanted}" : $"Axiom expected {wanted} and met '{Now.Text}'");

    private SourceSpan SpanOf(KotlinToken token) => new(file, token.Line, token.Column, token.EndLine, token.EndColumn);

    private SourceSpan SpanFrom(KotlinToken first) => new(file, first.Line, first.Column, Before.EndLine, Before.EndColumn);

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

    /// <summary>Reads what stands inside round or square brackets, where a line's end means nothing, or inside braces, where it does.</summary>
    private T Inside<T>(bool heldOpen, Func<T> read)
    {
        var (heldBefore, tookBefore) = (_isHeldOpen, _takesALambda);
        (_isHeldOpen, _takesALambda) = (heldOpen, true);
        try
        {
            return read();
        }
        finally
        {
            (_isHeldOpen, _takesALambda) = (heldBefore, tookBefore);
        }
    }

    /// <summary>Items with commas between them, up to the sign that closes them; a comma may follow the last.</summary>
    private List<T> Listed<T>(string closing, Func<T> read) => Inside(heldOpen: true, () =>
    {
        var items = new List<T>();
        while (!IsSign(closing))
        {
            items.Add(read());
            if (!TakeSign(",")) break;
        }

        Need(closing);
        return items;
    });

    /// <summary>The place just after the bracket that closes the one at a place, or -1 where nothing does.</summary>
    private int AfterClosing(int at, string opening, string closing)
    {
        for (var open = 0; at < tokens.Count; at++)
        {
            if (IsSign(tokens[at], opening)) open++;
            else if (IsSign(tokens[at], closing) && --open == 0) return at + 1;
        }

        return -1;
    }

    // ---- The top of the file ----

    private void Header()
    {
        while (IsSign("@") && IsWord(Ahead(), "file") && IsSign(Ahead(2), ":")) Annotation([]);

        if (TakeWord("package")) Package = Path();
        while (TakeSign(";"))
        {
        }

        while (IsWord("import") && Ahead().Kind == KotlinTokenKind.Name && !Ahead().OnNewLine)
        {
            _at++;
            var path = Path();
            var name = path[(path.LastIndexOf('.') + 1)..];
            if (TakeSign("."))
            {
                Need("*");
                name = "*";
            }
            else if (TakeWord("as"))
            {
                name = NeedName().Text;
            }

            BroughtIn.Add((path, name));
            while (TakeSign(";"))
            {
            }
        }
    }

    private string Path()
    {
        var words = new List<string> { NeedPathWord() };
        while (IsSign(".") && Ahead().Kind == KotlinTokenKind.Name)
        {
            _at++;
            words.Add(NeedPathWord());
        }

        return string.Join('.', words);
    }

    private string NeedPathWord() => Now.Kind == KotlinTokenKind.Name ? Take().Text : throw Unexpected("a name");

    // ---- What stands before a declaration ----

    /// <summary>An annotation: @Test, @get:Rule, @Suppress("unused"), @[A B].</summary>
    private void Annotation(List<string> names)
    {
        Need("@");
        if (IsName(Now) && IsSign(Ahead(), ":") && Ahead().Touches && !IsSign(Ahead(2), ":")) _at += 2;

        if (TakeSign("["))
        {
            while (!IsSign("]")) AnnotationsName(names);
            _at++;
            return;
        }

        AnnotationsName(names);
    }

    /// <summary>What a function marked @Deprecated(level = DeprecationLevel.HIDDEN) is noted as: no call finds it.</summary>
    internal const string HiddenFromCalls = "hidden from calls";

    private void AnnotationsName(List<string> names)
    {
        var first = _at;
        NameOfAnAnnotation(names);
        if (tokens.Skip(first).Take(_at - first).Any(token => token is { Kind: KotlinTokenKind.Name, Text: "HIDDEN" })) names.Add(HiddenFromCalls);
    }

    private void NameOfAnAnnotation(List<string> names)
    {
        var path = Path();
        names.Add(path[(path.LastIndexOf('.') + 1)..]);
        if (IsSign("<") && Now.Touches) TypeArguments();
        if (IsSign("(") && Now.Touches) Arguments();
    }

    /// <summary>The words and annotations before a declaration.</summary>
    private (List<string> Words, List<string> Annotations) WhatStandsBefore()
    {
        var (words, annotations) = (new List<string>(), new List<string>());
        while (true)
        {
            if (IsSign("@")) Annotation(annotations);
            else if (Now is { Kind: KotlinTokenKind.Name, IsQuoted: false } && WordsBeforeADeclaration.Contains(Now.Text) && GoesOnToADeclaration(_at + 1)) words.Add(Take().Text);
            else if (IsWord("fun") && IsWord(Ahead(), "interface")) words.Add(Take().Text);
            else if (IsWord("context") && IsSign(Ahead(), "(") && AfterClosing(_at + 1, "(", ")") is > 0 and var after && GoesOnToADeclaration(after)) _at = after;
            else return (words, annotations);
        }
    }

    /// <summary>Whether what stands at a place declares something, or is one more word before what does.</summary>
    private bool GoesOnToADeclaration(int at)
    {
        for (; at < tokens.Count; at++)
        {
            var token = tokens[at];
            if (IsSign(token, "@")) return true;
            if (token is not { Kind: KotlinTokenKind.Name, IsQuoted: false }) return false;
            if (token.Text is "val" or "var" or "fun" or "class" or "interface" or "object" or "typealias" or "constructor") return true;
            if (token.Text is "get" or "set") return true;
            if (token.Text == "context" && at + 1 < tokens.Count && IsSign(tokens[at + 1], "(")) return true;
            if (!WordsBeforeADeclaration.Contains(token.Text)) return IsAParametersName(at);
        }

        return false;
    }

    /// <summary>Whether a name is a parameter's, which a word such as vararg may stand before: vararg names: String.</summary>
    private bool IsAParametersName(int at) => at + 1 < tokens.Count && IsSign(tokens[at + 1], ":") && IsName(tokens[at]);

    // ---- Declarations ----

    private KotlinDeclaration Declaration(bool isLocal)
    {
        var first = Now;
        var (words, annotations) = WhatStandsBefore();
        return Declared(first, words, annotations, isLocal) ?? throw Unexpected("something declared");
    }

    /// <summary>What is declared here, or null where nothing is.</summary>
    private KotlinDeclaration? Declared(KotlinToken first, List<string> words, List<string> annotations, bool isLocal)
    {
        KotlinDeclaration? declared = Now is not { Kind: KotlinTokenKind.Name, IsQuoted: false } ? null : Now.Text switch
        {
            "val" or "var" => Property(first, isLocal),
            "fun" => Nested(() => Function(first)),
            "class" or "interface" => Nested(() => Class(first, words)),
            "object" when !isLocal || IsName(Ahead()) => Nested(() => Object(first, words)),
            "typealias" => TypeName(first),
            "constructor" when !isLocal => Constructor(first),
            "init" when !isLocal && IsSign(Ahead(), "{") => Start(first),
            _ => null,
        };

        return declared is null ? null : declared with { Words = words, Annotations = annotations };
    }

    private KotlinTypeName TypeName(KotlinToken first)
    {
        _at++;
        var name = NeedName().Text;
        SkipTypeParameters();
        Need("=");
        return new KotlinTypeName(SpanFrom(first), name, Type()) is var named ? named with { Span = SpanFrom(first) } : named;
    }

    private KotlinStart Start(KotlinToken first)
    {
        _at++;
        var body = Block();
        return new KotlinStart(SpanFrom(first), body);
    }

    private KotlinConstructor Constructor(KotlinToken first)
    {
        _at++;
        var parameters = Parameters();
        string? callsFirst = null;
        IReadOnlyList<KotlinArgument> arguments = [];
        if (TakeSign(":"))
        {
            callsFirst = IsWord("this") || IsWord("super") ? Take().Text : throw Unexpected("'this' or 'super'");
            arguments = Arguments();
        }

        var body = IsSign("{") ? Block() : null;
        return new KotlinConstructor(SpanFrom(first), parameters, callsFirst, arguments, body);
    }

    /// <summary>
    /// The name a function or a property is declared with, and the type it is one of where that is written before it:
    /// List&lt;Int&gt;.second. Null for the name where there is none, as in fun(n: Int) = n * 2.
    /// </summary>
    private (KotlinType? Of, KotlinToken? Name) DeclaredName(bool isFunction)
    {
        var (start, open, name) = (_at, 0, -1);
        for (var at = _at; at < tokens.Count && name < 0; at++)
        {
            var (token, next) = (tokens[at], tokens[Math.Min(at + 1, tokens.Count - 1)]);
            if (IsSign(token, "<") || IsSign(token, "(")) open++;
            else if (IsSign(token, ">") || IsSign(token, ")")) open--;
            else if (open == 0 && IsName(token) && (isFunction ? IsSign(next, "(") : !(IsSign(next, ".") || IsSign(next, "?.") || IsSign(next, "<") || IsSign(next, "?")))) name = at;
            else if (token.Kind == KotlinTokenKind.End || open == 0 && (IsSign(token, "{") || IsSign(token, "="))) break;

            // fun Int.(other: Int) = this + other has a type, and no name.
            if (isFunction && open == 0 && IsSign(token, ".") && IsSign(next, "(")) return (TypeUpTo(at), null);
            if (isFunction && at == start && IsSign(token, "(") && AfterClosing(at, "(", ")") is var after && !(after > 0 && after < tokens.Count && (IsSign(tokens[after], ".") || IsSign(tokens[after], "?.") || IsSign(tokens[after], "?")))) return (null, null);
        }

        if (name < 0) throw Unexpected("a name");
        if (name == _at) return (null, Take());

        var of = TypeUpTo(name - 1);
        return (of, NeedName());
    }

    /// <summary>The type between here and a dot, which is gone past.</summary>
    private KotlinType TypeUpTo(int dot)
    {
        if (dot <= _at || !IsSign(tokens[dot], ".") && !IsSign(tokens[dot], "?.")) throw Unexpected("a name");

        var end = tokens[dot] with { Kind = KotlinTokenKind.End, Text = "" };
        var inside = new KotlinParser(file, [.. tokens.Skip(_at).Take(dot - _at), end], _depth, _mayBeAnything);
        inside.SkipAnnotations();
        var type = inside.Type();
        if (inside.Now.Kind != KotlinTokenKind.End) throw Unexpected("a name");

        var mayBeNull = IsSign(tokens[dot], "?.");
        _at = dot + 1;
        return mayBeNull ? type with { Nullable = true, Written = type.Written + "?" } : type;
    }

    private void SkipAnnotations()
    {
        while (IsSign("@")) Annotation([]);
    }

    private KotlinFunction Function(KotlinToken first)
    {
        NeedWord("fun");
        SkipTypeParameters();
        var (of, name) = DeclaredName(isFunction: true);
        var parameters = Parameters();
        var gives = TakeSign(":") ? Type() : null;
        SkipConditionsOnTypes();

        var (body, givesItsBody) = FunctionsBody();
        return new KotlinFunction(SpanFrom(first), name?.Text, SpanOf(name ?? first), parameters, gives, body, givesItsBody) { Of = of };
    }

    private (KotlinExpr? Body, bool GivesItsBody) FunctionsBody()
    {
        if (IsSign("{")) return (Block(), false);
        return TakeSign("=") ? (Expression(), true) : (null, false);
    }

    private IReadOnlyList<KotlinParameter> Parameters()
    {
        Need("(");
        return Listed(")", () =>
        {
            var first = Now;
            var (words, _) = WhatStandsBefore();
            var holds = IsWord("val") || IsWord("var") ? Take().Text : null;
            var name = NeedName().Text;
            var type = TakeSign(":") ? Type() : null;
            var usual = TakeSign("=") ? Expression() : null;
            return new KotlinParameter(SpanFrom(first), name, type, usual, holds, words.Contains("vararg"), null);
        });
    }

    private KotlinDeclaration Property(KotlinToken first, bool isLocal)
    {
        var changes = Take().Text == "var";
        SkipTypeParameters();

        if (IsSign("("))
        {
            _at++;
            var names = Listed(")", NameTakenApart);
            var from = TakeSign("=") ? Expression() : null;
            return new KotlinSeveral(SpanFrom(first), names, changes, from);
        }

        var (of, name) = DeclaredName(isFunction: false);
        var type = TakeSign(":") ? Type() : null;
        SkipConditionsOnTypes();

        KotlinExpr? value = null, by = null;
        if (TakeSign("=")) value = Expression();
        else if (IsWord("by") && !isLocal || IsWord("by") && !IsOnANewLine)
        {
            _at++;
            by = Expression();
        }

        KotlinAccessor? get = null, set = null;
        while (!isLocal && Accessor() is var (accessor, isGet) && accessor is not null)
        {
            if (isGet) get = accessor;
            else set = accessor;
        }

        return new KotlinProperty(SpanFrom(first), name!.Text, SpanOf(name), changes, type, value) { By = by, Of = of, Get = get, Set = set };
    }

    /// <summary>One of the names a value is taken apart into, whose type may be written after it.</summary>
    private string NameTakenApart()
    {
        SkipAnnotations();
        var name = NeedName().Text;
        if (TakeSign(":")) Type();
        return name;
    }

    /// <summary>A property's get or set, or null where what stands here is neither.</summary>
    private (KotlinAccessor? Accessor, bool IsGet) Accessor()
    {
        var start = _at;
        if (IsSign(";") && (IsWord(Ahead(), "get") || IsWord(Ahead(), "set"))) _at++;

        var first = Now;
        while (IsSign("@") || Now is { Kind: KotlinTokenKind.Name, IsQuoted: false } && WordsBeforeADeclaration.Contains(Now.Text))
        {
            if (IsSign("@")) Annotation([]);
            else _at++;
        }

        if (!IsWord("get") && !IsWord("set") || !IsSign(Ahead(), "(") && !(Ahead().OnNewLine || IsSign(Ahead(), "}") || IsSign(Ahead(), ";") || Ahead().Kind == KotlinTokenKind.End))
        {
            _at = start;
            return (null, false);
        }

        var isGet = Take().Text == "get";
        if (!IsSign("(") || Now.OnNewLine) return (new KotlinAccessor(SpanFrom(first), null, null, false), isGet);

        var parameters = Parameters();
        if (TakeSign(":")) Type();
        var (body, givesItsBody) = FunctionsBody();
        return (new KotlinAccessor(SpanFrom(first), parameters.FirstOrDefault()?.Name, body, givesItsBody), isGet);
    }

    // ---- Classes ----

    private KotlinClass Object(KotlinToken first, List<string> words)
    {
        NeedWord("object");
        var name = IsName(Now) && !Now.OnNewLine ? Take() : null;
        var above = TakeSign(":") ? WhatItIsMadeFrom() : [];
        var members = IsSign("{") ? Members() : [];
        return new KotlinClass(SpanFrom(first), words.Contains("companion") ? KotlinKind.Companion : KotlinKind.Object, name?.Text, SpanOf(name ?? first), null, above, members);
    }

    private KotlinClass Class(KotlinToken first, List<string> words)
    {
        var kind = Take().Text == "interface" ? KotlinKind.Interface : words.Contains("enum") ? KotlinKind.Enum : KotlinKind.Class;
        var name = NeedName();
        SkipTypeParameters();

        var parameters = OwnConstructor();
        var above = TakeSign(":") ? WhatItIsMadeFrom() : [];
        SkipConditionsOnTypes();
        var members = IsSign("{") ? Members(kind == KotlinKind.Enum) : [];
        return new KotlinClass(SpanFrom(first), kind, name.Text, SpanOf(name), parameters, above, members);
    }

    /// <summary>What a class's own constructor takes: (val name: String), private constructor(), or null where none is written.</summary>
    private IReadOnlyList<KotlinParameter>? OwnConstructor()
    {
        if (IsSign("(")) return Parameters();

        var start = _at;
        while (IsSign("@") || Now is { Kind: KotlinTokenKind.Name, IsQuoted: false } && WordsBeforeADeclaration.Contains(Now.Text))
        {
            if (IsSign("@")) Annotation([]);
            else _at++;
        }

        if (TakeWord("constructor") && IsSign("(")) return Parameters();
        _at = start;
        return null;
    }

    private List<KotlinAbove> WhatItIsMadeFrom()
    {
        var above = new List<KotlinAbove>();
        do
        {
            SkipAnnotations();
            var first = Now;
            var type = Type();
            var arguments = IsSign("(") && !Now.OnNewLine ? Arguments() : null;
            var by = TakeWord("by") ? WithoutALambda(Expression) : null;
            above.Add(new KotlinAbove(SpanFrom(first), type, arguments, by));
        }
        while (TakeSign(","));

        return above;
    }

    private T WithoutALambda<T>(Func<T> read)
    {
        var before = _takesALambda;
        _takesALambda = false;
        try
        {
            return read();
        }
        finally
        {
            _takesALambda = before;
        }
    }

    private List<KotlinDeclaration> Members(bool startsWithCases = false)
    {
        Need("{");
        return Inside(heldOpen: false, () =>
        {
            var members = new List<KotlinDeclaration>();
            if (startsWithCases) Cases(members);
            while (!TakeSign("}"))
            {
                if (!TakeSign(";")) members.Add(Declaration(isLocal: false));
            }

            return members;
        });
    }

    /// <summary>The cases of an enum: RED, GREEN(2), BLUE { ... };</summary>
    private void Cases(List<KotlinDeclaration> members)
    {
        while (!IsSign("}") && !TakeSign(";"))
        {
            var (start, first) = (_at, Now);
            SkipAnnotations();
            if (!IsName(Now) || !(IsSign(Ahead(), ",") || IsSign(Ahead(), ";") || IsSign(Ahead(), "}") || IsSign(Ahead(), "(") || IsSign(Ahead(), "{")))
            {
                _at = start;
                return;
            }

            var name = Take();
            var above = new List<KotlinAbove>();
            if (IsSign("("))
            {
                var opening = Now;
                var arguments = Arguments();
                above.Add(new KotlinAbove(SpanFrom(opening), null, arguments, null));
            }

            var own = IsSign("{") ? Members() : [];
            members.Add(new KotlinClass(SpanFrom(first), KotlinKind.Case, name.Text, SpanOf(name), null, above, own));
            TakeSign(",");
        }
    }

    // ---- Types ----

    private KotlinType Type() => Nested(() =>
    {
        SkipAnnotations();
        var (first, start) = (Now, _at);
        string name;
        IReadOnlyList<KotlinType> arguments = [];
        var mayBeNull = false;

        // context(Scope) Project.() -> Unit is a function's type, handed a Scope as well.
        if (IsWord("context") && IsSign(Ahead(), "(") && AfterClosing(_at + 1, "(", ")") is > 0 and var handed) _at = handed;
        if (IsWord("suspend") && (IsSign(Ahead(), "(") || IsName(Ahead()) && !Ahead().OnNewLine)) _at++;

        if (IsSign("("))
        {
            var after = AfterClosing(_at, "(", ")");
            if (after > 0 && after < tokens.Count && IsSign(tokens[after], "->")) (name, arguments) = ("fun", FunctionsType());
            else
            {
                _at++;
                var inner = Inside(heldOpen: true, Type);
                Need(")");
                (name, arguments, mayBeNull) = (inner.Name, inner.Arguments, inner.Nullable);
            }
        }
        else
        {
            name = NeedName().Text;
            if (IsSign("<")) arguments = TypeArguments();
            while (IsSign(".") && IsName(Ahead()))
            {
                _at++;
                name = Take().Text;
                arguments = IsSign("<") ? TypeArguments() : [];
            }
        }

        while (IsSign("?") && !Now.OnNewLine)
        {
            _at++;
            mayBeNull = true;
        }

        // Int.(String) -> Unit, a function of an Int: the dot after ? is one sign with it.
        if ((IsSign(".") || IsSign("?.")) && IsSign(Ahead(), "("))
        {
            _at++;
            (name, arguments, mayBeNull) = ("fun", FunctionsType(), false);
        }

        // T & Any is T with no null in it.
        var mayBeAnything = _mayBeAnything.Contains(name);
        if (IsSign("&") && !Now.OnNewLine)
        {
            _at++;
            Type();
            (mayBeNull, mayBeAnything) = (false, false);
        }

        return new KotlinType(SpanFrom(first), name, arguments, mayBeNull, WrittenFrom(start)) { MayBeAnything = mayBeAnything };
    });

    private string WrittenFrom(int start) => string.Concat(tokens.Skip(start).Take(_at - start).Select(token => token.IsQuoted ? $"`{token.Text}`" : token.Text));

    /// <summary>(Int, name: String) -> Unit, whose types come first and what it gives last.</summary>
    private List<KotlinType> FunctionsType()
    {
        Need("(");
        var types = Listed(")", () =>
        {
            SkipAnnotations();
            if (IsName(Now) && IsSign(Ahead(), ":")) _at += 2;
            return Type();
        });
        Need("->");
        types.Add(Type());
        return types;
    }

    private List<KotlinType> TypeArguments()
    {
        Need("<");
        return Listed(">", () =>
        {
            SkipAnnotations();
            var (first, start) = (Now, _at);
            if (TakeSign("*")) return new KotlinType(SpanFrom(first), "*", [], true, "*");

            if (!TakeWord("in") && IsWord("out") && !IsSign(Ahead(), ">") && !IsSign(Ahead(), ",") && !IsSign(Ahead(), ".")) _at++;
            var type = Type();
            return type with { Written = WrittenFrom(start) };
        });
    }

    private void SkipTypeParameters()
    {
        if (!IsSign("<")) return;

        var after = AfterClosing(_at, "<", ">");
        if (after < 0) throw Unexpected("a name");

        // A name first, or after a comma or a word such as reified, is one it takes; what stands after its colon is a type there is.
        for (var at = _at; at < after - 1; at++)
            if (IsName(tokens[at + 1]) && (IsSign(tokens[at], "<") && at == _at || IsSign(tokens[at], ",") || tokens[at].Text is "reified" or "in" or "out")) _mayBeAnything.Add(tokens[at + 1].Text);
        _at = after;
    }

    /// <summary>where T : Comparable&lt;T&gt;, T : Any</summary>
    private void SkipConditionsOnTypes()
    {
        if (!IsWord("where") || !(IsName(Ahead()) || IsSign(Ahead(), "@"))) return;

        do
        {
            _at++;
            SkipAnnotations();
            NeedName();
            Need(":");
            Type();
        }
        while (IsSign(","));
    }
}
