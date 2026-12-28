using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Frontends;

/// <summary>
/// Reads Rust source into its syntax tree. It takes every form of the 2024 edition a program is written in; what it cannot read
/// it says, with the line, and the file is then not read at all rather than in part.
/// </summary>
/// <remarks>
/// A macro's arguments are only expressions where the macro says so, so those of the standard library's own macros are read as
/// expressions and any other macro's are kept as the names written in it.
/// </remarks>
internal sealed partial class RustParser(string file, IReadOnlyList<RustToken> tokens)
{
    /// <summary>How deep brackets, blocks and expressions may be nested: past it a file is refused rather than the stack overflowed.</summary>
    private const int DeepestNesting = 220;

    private sealed class CannotRead(int line, string what) : Exception($"line {line}: {what}");

    private readonly List<RustToken> _tokens = [.. tokens];
    private int _at;
    private int _depth;

    /// <summary>Why the file could not be read, or null when it was.</summary>
    public string? Problem { get; private set; }

    public IReadOnlyList<RustItem> ParseFile()
    {
        try
        {
            var items = new List<RustItem>();
            SkipInnerAttributes();
            while (Now.Kind != RustTokenKind.End) items.AddRange(Items());
            return items;
        }
        catch (CannotRead cannot)
        {
            Problem = cannot.Message;
            return [];
        }
    }

    // ---- Tokens ----

    private RustToken Now => _tokens[_at];

    private RustToken Ahead(int by = 1) => _tokens[Math.Min(_at + by, _tokens.Count - 1)];

    private RustToken Before => _tokens[Math.Max(_at - 1, 0)];

    private RustToken Take() => _tokens[_at < _tokens.Count - 1 ? _at++ : _at];

    private bool IsSign(string sign) => IsSign(Now, sign);

    private static bool IsSign(RustToken token, string sign) => token.Kind == RustTokenKind.Sign && token.Text == sign;

    private bool IsWord(string word) => IsWord(Now, word);

    private static bool IsWord(RustToken token, string word) => token.Kind == RustTokenKind.Name && token.Text == word;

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

    private string NeedName()
    {
        if (Now.Kind != RustTokenKind.Name) throw Unexpected("a name");
        return Take().Text;
    }

    private CannotRead Unexpected(string wanted) =>
        new(Now.Line, Now.Kind == RustTokenKind.End ? $"the file ends where Axiom expected {wanted}" : $"Axiom expected {wanted} and met '{Now.Text}'");

    /// <summary>Takes the first character of a sign made of two - the > of >>, the &amp; of &amp;&amp;, the | of || - leaving the rest to be read next.</summary>
    private bool TakeFirstOf(string sign)
    {
        if (TakeSign(sign)) return true;
        if (Now.Kind != RustTokenKind.Sign || Now.Text.Length <= sign.Length || !Now.Text.StartsWith(sign, StringComparison.Ordinal)) return false;

        _tokens[_at] = Now with { Text = Now.Text[sign.Length..], Column = Now.Column + sign.Length };
        return true;
    }

    private void NeedFirstOf(string sign)
    {
        if (!TakeFirstOf(sign)) throw Unexpected($"'{sign}'");
    }

    private SourceSpan SpanFrom(RustToken first) => new(file, first.Line, first.Column, Before.EndLine, Before.EndColumn);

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

    /// <summary>Items with commas between them, up to the sign that closes them; a comma may follow the last.</summary>
    private List<T> Listed<T>(string closing, Func<T> read)
    {
        var items = new List<T>();
        while (!IsSign(closing))
        {
            items.Add(read());
            if (!TakeSign(",")) break;
        }

        Need(closing);
        return items;
    }

    // ---- Attributes ----

    private void SkipInnerAttributes()
    {
        while (IsSign("#") && IsSign(Ahead(), "!") && IsSign(Ahead(2), "["))
        {
            _at += 2;
            SkipBracketed();
        }
    }

    private List<string> Attributes()
    {
        var attributes = new List<string>();
        while (IsSign("#"))
        {
            _at++;
            TakeSign("!");
            var first = _at;
            SkipBracketed();
            attributes.Add(string.Concat(_tokens.Skip(first + 1).Take(_at - first - 2).Select(token => token.Text)));
        }

        return attributes;
    }

    /// <summary>Goes past an opening bracket and all it holds, each bracket in it closed by its own kind.</summary>
    private void SkipBracketed()
    {
        var closings = new Stack<string>();
        do
        {
            if (Now.Kind == RustTokenKind.End) throw Unexpected("a closing bracket");
            var token = Take();
            if (token.Kind != RustTokenKind.Sign) continue;

            switch (token.Text)
            {
                case "(": closings.Push(")"); break;
                case "[": closings.Push("]"); break;
                case "{": closings.Push("}"); break;
                case ")" or "]" or "}":
                    if (closings.Count == 0 || closings.Pop() != token.Text) throw new CannotRead(token.Line, $"this '{token.Text}' closes nothing");
                    break;
            }
        }
        while (closings.Count > 0);
    }

    // ---- Items ----

    /// <summary>One item - or several, as one <c>use</c> line can bring in several names.</summary>
    private IReadOnlyList<RustItem> Items()
    {
        if (TakeSign(";")) return [];

        var attributes = Attributes();
        var read = Item();
        return attributes.Count == 0 ? read : read.Select(item => item with { Attributes = attributes }).ToList();
    }

    private void SkipVisibility()
    {
        if (!TakeWord("pub")) return;
        if (IsSign("(") && Ahead().Kind == RustTokenKind.Name && Ahead().Text is "crate" or "self" or "super" or "in") SkipBracketed();
    }

    /// <summary>Whether what comes next is an item rather than a statement, once its attributes are read.</summary>
    private bool StartsItem()
    {
        if (Now.Kind != RustTokenKind.Name) return false;

        return Now.Text switch
        {
            "pub" or "fn" or "struct" or "enum" or "trait" or "mod" or "use" or "static" or "type" or "impl" => true,
            "const" => !IsSign(Ahead(), "{"),
            "unsafe" => Ahead().Kind == RustTokenKind.Name && Ahead().Text is "fn" or "impl" or "trait" or "extern",
            "async" => IsWord(Ahead(), "fn") || IsWord(Ahead(), "unsafe") && IsWord(Ahead(2), "fn"),
            "extern" => true,
            "union" => Ahead().Kind == RustTokenKind.Name && (IsSign(Ahead(2), "{") || IsSign(Ahead(2), "<")),
            "macro_rules" => IsSign(Ahead(), "!"),
            _ => false,
        };
    }

    private IReadOnlyList<RustItem> Item()
    {
        var first = Now;
        SkipVisibility();

        if (IsWord("const") && !(Ahead().Kind == RustTokenKind.Name && Ahead().Text is "fn" or "unsafe" or "async" or "extern")) return [ConstantItem(first)];

        var isAsync = false;
        while (Now.Kind == RustTokenKind.Name && Now.Text is "const" or "async" or "unsafe" or "extern" or "default" or "safe" or "auto")
        {
            if (IsWord("extern"))
            {
                _at++;
                if (Now.Kind == RustTokenKind.Text) _at++;
                if (IsSign("{"))
                {
                    SkipBracketed();
                    return [new RustOther(SpanFrom(first), "extern")];
                }

                if (TakeWord("crate"))
                {
                    var crate = NeedName();
                    if (TakeWord("as")) NeedName();
                    Need(";");
                    return [new RustOther(SpanFrom(first), crate)];
                }

                continue;
            }

            isAsync |= IsWord("async");
            _at++;
        }

        if (Now.Kind != RustTokenKind.Name) throw Unexpected("something declared");

        switch (Now.Text)
        {
            case "fn": return [FunctionItem(first, isAsync)];
            case "struct" or "union": return [StructItem(first)];
            case "enum": return [EnumItem(first)];
            case "impl": return [ImplementationItem(first)];
            case "trait": return [TraitItem(first)];
            case "static": return [ConstantItem(first)];
            case "type": return [AliasItem(first)];
            case "use":
                _at++;
                var uses = new List<RustItem>();
                TakeSign("::");
                UseTree(first, [], uses);
                Need(";");
                return uses;

            case "mod":
                _at++;
                var name = NeedName();
                if (TakeSign(";")) return [new RustModule(SpanFrom(first), name, null)];
                Need("{");
                SkipInnerAttributes();
                var items = new List<RustItem>();
                while (!IsSign("}")) items.AddRange(Nested(Items));
                Need("}");
                return [new RustModule(SpanFrom(first), name, items)];
        }

        // macro_rules! name { ... }, and a macro called where an item goes: thread_local! { ... }.
        var words = PathWords();
        if (!TakeSign("!")) throw Unexpected("something declared");
        if (Now.Kind == RustTokenKind.Name) _at++;
        var braces = IsSign("{");
        SkipBracketed();
        if (!braces) TakeSign(";");
        return [new RustOther(SpanFrom(first), words[^1])];
    }

    private List<string> PathWords()
    {
        var words = new List<string> { NeedName() };
        while (IsSign("::") && Ahead().Kind == RustTokenKind.Name)
        {
            _at++;
            words.Add(Take().Text);
        }

        return words;
    }

    private void UseTree(RustToken first, List<string> before, List<RustItem> uses)
    {
        if (TakeSign("*"))
        {
            uses.Add(new RustUse(SpanFrom(first), "*", before));
            return;
        }

        if (TakeSign("{"))
        {
            Listed("}", () =>
            {
                TakeSign("::");
                Nested(() =>
                {
                    UseTree(first, [.. before], uses);
                    return true;
                });
                return true;
            });
            return;
        }

        var path = new List<string>(before);
        path.Add(NeedName());
        if (TakeSign("::"))
        {
            Nested(() =>
            {
                UseTree(first, path, uses);
                return true;
            });
            return;
        }

        if (path.Count > 1 && path[^1] == "self") path.RemoveAt(path.Count - 1);
        var called = TakeWord("as") ? NeedName() : path[^1];
        uses.Add(new RustUse(SpanFrom(first), called, path));
    }

    private RustConstant ConstantItem(RustToken first)
    {
        var isStatic = Take().Text == "static";
        var canChange = TakeWord("mut");
        var name = NeedName();
        var type = TakeSign(":") ? Type() : new RustType(SpanFrom(first), "_", []);
        var value = TakeSign("=") ? Expression() : null;
        Need(";");
        return new RustConstant(SpanFrom(first), name, type, value, isStatic, canChange);
    }

    private RustItem AliasItem(RustToken first)
    {
        NeedWord("type");
        var name = NeedName();
        TypeParameters();
        if (TakeSign(":")) Bounds();
        SkipWhere();
        var type = TakeSign("=") ? Type() : null;
        SkipWhere();
        Need(";");
        return type is null ? new RustOther(SpanFrom(first), name) : new RustAlias(SpanFrom(first), name, type);
    }

    private RustStruct StructItem(RustToken first)
    {
        _at++;
        var name = NeedName();
        var parameters = TypeParameters();
        SkipWhere();

        IReadOnlyList<RustFieldDeclared> fields = [];
        if (IsSign("{"))
        {
            fields = NamedFields();
        }
        else
        {
            if (IsSign("(")) fields = NumberedFields();
            SkipWhere();
            Need(";");
        }

        return new RustStruct(SpanFrom(first), name, fields) { TypeParameters = parameters };
    }

    private List<RustFieldDeclared> NamedFields()
    {
        Need("{");
        return Listed("}", () =>
        {
            Attributes();
            var first = Now;
            SkipVisibility();
            var name = NeedName();
            Need(":");
            var type = Type();
            if (TakeSign("=")) Expression();
            return new RustFieldDeclared(SpanFrom(first), name, type);
        });
    }

    private List<RustFieldDeclared> NumberedFields()
    {
        Need("(");
        var place = 0;
        return Listed(")", () =>
        {
            Attributes();
            var first = Now;
            SkipVisibility();
            var type = Type();
            return new RustFieldDeclared(SpanFrom(first), (place++).ToString(), type);
        });
    }

    private RustEnum EnumItem(RustToken first)
    {
        _at++;
        var name = NeedName();
        TypeParameters();
        SkipWhere();
        Need("{");
        var variants = Listed("}", () =>
        {
            Attributes();
            var variant = Now;
            SkipVisibility();
            var called = NeedName();
            var fields = IsSign("{") ? NamedFields() : IsSign("(") ? NumberedFields() : [];
            if (TakeSign("=")) Expression();
            return new RustVariant(SpanFrom(variant), called, fields);
        });

        return new RustEnum(SpanFrom(first), name, variants);
    }

    private RustImplementation ImplementationItem(RustToken first)
    {
        NeedWord("impl");
        var parameters = IsSign("<") ? TypeParameters() : [];
        TakeWord("const");
        TakeSign("!");
        var type = Type();
        string? trait = null;
        if (TakeWord("for"))
        {
            trait = type.Name;
            type = Type();
        }

        SkipWhere();
        while (type.Name == "&" && type.Arguments is [var pointedAt]) type = pointedAt;
        var members = Members();
        return new RustImplementation(SpanFrom(first), type.Name, trait, false, members) { TypeParameters = parameters };
    }

    private RustImplementation TraitItem(RustToken first)
    {
        NeedWord("trait");
        var name = NeedName();
        var parameters = TypeParameters();
        if (TakeSign(":")) Bounds();
        SkipWhere();
        var members = Members();
        return new RustImplementation(SpanFrom(first), name, null, true, members) { TypeParameters = parameters };
    }

    private List<RustItem> Members()
    {
        Need("{");
        SkipInnerAttributes();
        var members = new List<RustItem>();
        while (!IsSign("}")) members.AddRange(Nested(Items));
        Need("}");
        return members;
    }

    private RustFunction FunctionItem(RustToken first, bool isAsync)
    {
        NeedWord("fn");
        var name = NeedName();
        var typeParameters = TypeParameters();
        Need("(");
        var self = SelfParameter();
        var parameters = Listed(")", () =>
        {
            Attributes();

            // A trait's old way of naming no parameter, and the ... of a C function.
            if (TakeSign("...")) return ((RustPattern)new RustAnything(SpanFrom(Before)), new RustType(SpanFrom(Before), "_", []));
            var pattern = PatternNoEither();
            Need(":");
            return (pattern, TakeSign("...") ? new RustType(SpanFrom(Before), "_", []) : Type());
        });

        var returns = TakeSign("->") ? Type() : null;
        SkipWhere();
        var body = TakeSign(";") ? null : Block();
        return new RustFunction(SpanFrom(first), name, self, parameters, returns, body) { TypeParameters = typeParameters, IsAsync = isAsync };
    }

    private RustSelf SelfParameter()
    {
        var at = _at;
        Attributes();
        var self = RustSelf.None;

        if (IsSign("&"))
        {
            _at++;
            if (Now.Kind == RustTokenKind.Lifetime) _at++;
            var changing = TakeWord("mut");
            if (TakeWord("self")) self = changing ? RustSelf.Changing : RustSelf.Shared;
        }
        else
        {
            TakeWord("mut");
            if (IsWord("self") && !IsSign(Ahead(), "::"))
            {
                _at++;
                self = RustSelf.Whole;

                // self: &mut Self, self: Box<Self>.
                if (TakeSign(":") && Type() is { Name: "&" } type) self = type.Mutable ? RustSelf.Changing : RustSelf.Shared;
            }
        }

        if (self == RustSelf.None)
        {
            _at = at;
            return self;
        }

        if (!IsSign(")")) Need(",");
        return self;
    }

    // ---- Generics ----

    /// <summary>The names of the types a declaration is written over: T and N of <c>&lt;'a, T: Clone, const N: usize&gt;</c>.</summary>
    private List<string> TypeParameters()
    {
        var names = new List<string>();
        if (!TakeSign("<")) return names;

        while (!IsSign(">"))
        {
            Attributes();
            if (Now.Kind == RustTokenKind.Lifetime)
            {
                _at++;
                if (TakeSign(":")) Bounds();
            }
            else if (TakeWord("const"))
            {
                NeedName();
                Need(":");
                Type();
                if (TakeSign("=")) GenericArgument();
            }
            else
            {
                names.Add(NeedName());
                if (TakeSign(":")) Bounds();
                if (TakeSign("=")) Type();
            }

            if (!TakeSign(",")) break;
        }

        NeedFirstOf(">");
        return names;
    }

    /// <summary>What a type has to be, after its colon: <c>Clone + 'a + ?Sized</c>. Gives back the traits' types.</summary>
    private List<RustType> Bounds()
    {
        var bounds = new List<RustType>();
        do
        {
            if (Now.Kind == RustTokenKind.Lifetime)
            {
                _at++;
                continue;
            }

            if (IsSign("{") || IsSign(",") || IsSign(";") || IsSign("=") || IsSign(">") || IsSign(")")) break;

            // use<'a, T>, which says what a returned value holds on to.
            if (IsWord("use") && IsSign(Ahead(), "<"))
            {
                _at++;
                TypeArguments();
                continue;
            }

            var bracketed = TakeSign("(");
            TakeSign("?");
            TakeSign("~");
            TakeWord("const");
            TakeWord("async");
            SkipForLifetimes();
            bounds.Add(PathType(Now));
            if (bracketed) Need(")");
        }
        while (TakeSign("+"));

        return bounds;
    }

    private void SkipForLifetimes()
    {
        if (!IsWord("for") || !IsSign(Ahead(), "<")) return;
        _at++;
        TypeParameters();
    }

    private void SkipWhere()
    {
        if (!TakeWord("where")) return;

        while (!IsSign("{") && !IsSign(";") && !IsSign("="))
        {
            if (Now.Kind == RustTokenKind.Lifetime) _at++;
            else
            {
                SkipForLifetimes();
                Type();
            }

            Need(":");
            Bounds();
            if (!TakeSign(",")) break;
        }
    }

    // ---- Types ----

    private RustType Type() => Nested(ReadType);

    private RustType ReadType()
    {
        var first = Now;

        if (Now.Kind == RustTokenKind.Sign)
        {
            if (TakeFirstOf("&"))
            {
                if (Now.Kind == RustTokenKind.Lifetime) _at++;
                var mutable = TakeWord("mut");
                var pointedAt = Type();
                return new RustType(SpanFrom(first), "&", [pointedAt]) { Mutable = mutable };
            }

            if (TakeSign("*"))
            {
                var mutable = TakeWord("mut");
                if (!mutable) NeedWord("const");
                var pointedAt = Type();
                return new RustType(SpanFrom(first), "*", [pointedAt]) { Mutable = mutable };
            }

            if (TakeSign("!")) return new RustType(SpanFrom(first), "!", []);

            if (TakeSign("["))
            {
                var item = Type();
                if (TakeSign(";"))
                {
                    var length = Expression();
                    Need("]");
                    return new RustType(SpanFrom(first), "array", [item]) { Length = length };
                }

                Need("]");
                return new RustType(SpanFrom(first), "slice", [item]);
            }

            if (TakeSign("("))
            {
                var parts = new List<RustType>();
                var comma = false;
                while (!IsSign(")"))
                {
                    parts.Add(Type());
                    comma = TakeSign(",");
                    if (!comma) break;
                }

                Need(")");
                return parts.Count == 1 && !comma ? parts[0] : new RustType(SpanFrom(first), "tuple", parts);
            }

            if (!IsSign("::") && !IsSign("<") && !IsSign("<<")) throw Unexpected("a type");
            return PathType(first);
        }

        if (Now.Kind != RustTokenKind.Name) throw Unexpected("a type");
        SkipForLifetimes();

        if (IsWord("impl") || IsWord("dyn") && !IsSign(Ahead(), "::"))
        {
            var sort = Take().Text;
            var bounds = Bounds();
            return new RustType(SpanFrom(first), sort, bounds);
        }

        if (IsWord("unsafe") || IsWord("extern") || IsWord("fn"))
        {
            TakeWord("unsafe");
            if (TakeWord("extern") && Now.Kind == RustTokenKind.Text) _at++;
            NeedWord("fn");
            Need("(");
            var parameters = Listed(")", () =>
            {
                Attributes();
                if (TakeSign("...")) return new RustType(SpanFrom(Before), "_", []);
                if (Now.Kind == RustTokenKind.Name && IsSign(Ahead(), ":")) _at += 2;
                return Type();
            });
            if (TakeSign("->")) parameters.Add(Type());
            return new RustType(SpanFrom(first), "fn", parameters);
        }

        if (TakeWord("_")) return new RustType(SpanFrom(first), "_", []);

        // A trait written alone with others - Error + Send - was how dyn was written before 2021.
        return PathType(first);
    }

    private RustType PathType(RustToken first)
    {
        TakeSign("::");
        var words = new List<string>();
        IReadOnlyList<RustType> arguments = [];

        if (TakeFirstOf("<"))
        {
            // <T as Iterator>::Item is a type only the trait knows.
            Type();
            if (TakeWord("as")) Type();
            NeedFirstOf(">");
            words.Add("<>");
            Need("::");
        }

        while (true)
        {
            words.Add(NeedName());
            arguments = [];
            if (IsSign("::") && IsSign(Ahead(), "<")) _at++;

            if (IsSign("<") || IsSign("<<")) arguments = TypeArguments();
            else if (IsSign("(") && words[^1] is "Fn" or "FnMut" or "FnOnce" or "AsyncFn" or "AsyncFnMut" or "AsyncFnOnce")
            {
                _at++;
                var taken = Listed(")", Type);
                if (TakeSign("->")) taken.Add(Type());
                arguments = taken;
            }

            if (!IsSign("::") || Ahead().Kind != RustTokenKind.Name) break;
            _at++;
        }

        // A type given by a macro: vec_of![T].
        if (IsSign("!") && Ahead() is { Kind: RustTokenKind.Sign, Text: "(" or "[" or "{" })
        {
            _at++;
            SkipBracketed();
            return new RustType(SpanFrom(first), "_", []);
        }

        return new RustType(SpanFrom(first), words[0] == "<>" ? "_" : words[^1], arguments) { Before = words[..^1] };
    }

    private List<RustType> TypeArguments()
    {
        NeedFirstOf("<");
        var arguments = new List<RustType>();
        while (!IsSign(">") && !(Now.Kind == RustTokenKind.Sign && Now.Text.StartsWith('>')))
        {
            if (Now.Kind == RustTokenKind.Lifetime) _at++;
            else if (Now.Kind == RustTokenKind.Name && IsSign(Ahead(), "="))
            {
                // Item = T, which says what a trait's own type is.
                var called = Now;
                _at += 2;
                var given = GenericArgument();
                arguments.Add(new RustType(SpanFrom(called), called.Text + "=", [given]));
            }
            else
            {
                var argument = GenericArgument();
                if (TakeSign(":")) Bounds();
                arguments.Add(argument);
            }

            if (!TakeSign(",")) break;
        }

        NeedFirstOf(">");
        return arguments;
    }

    /// <summary>A type, or the number or block a <c>const N: usize</c> is given.</summary>
    private RustType GenericArgument()
    {
        var first = Now;
        if (IsSign("{"))
        {
            var block = Block();
            return new RustType(SpanFrom(first), "const", []) { Length = block };
        }

        if (Now.Kind is RustTokenKind.Whole or RustTokenKind.Character or RustTokenKind.Text or RustTokenKind.Byte || IsSign("-") || IsWord("true") || IsWord("false"))
        {
            var value = UnaryExpression();
            return new RustType(SpanFrom(first), "const", []) { Length = value };
        }

        return Type();
    }

    // ---- Patterns ----

    private RustPattern Pattern()
    {
        TakeSign("|");
        var first = Now;
        var pattern = PatternNoEither();
        if (!IsSign("|")) return pattern;

        var options = new List<RustPattern> { pattern };
        while (TakeSign("|")) options.Add(PatternNoEither());
        return new RustEitherPattern(SpanFrom(first), options);
    }

    private RustPattern PatternNoEither() => Nested(ReadPattern);

    /// <summary>The patterns between two brackets, where the <c>..</c> stands among them - or -1 - and the name <c>rest @ ..</c> gives what it takes.</summary>
    private (List<RustPattern> Items, int RestAt, string? RestName, bool Comma) PatternItems(string closing)
    {
        var items = new List<RustPattern>();
        var restAt = -1;
        string? restName = null;
        var comma = false;
        while (!IsSign(closing))
        {
            Attributes();
            if (IsSign("..") && (IsSign(Ahead(), ",") || IsSign(Ahead(), closing)))
            {
                _at++;
                restAt = items.Count;
            }
            else if (Now.Kind == RustTokenKind.Name && IsSign(Ahead(), "@") && IsSign(Ahead(2), ".."))
            {
                restName = Now.Text;
                restAt = items.Count;
                _at += 3;
            }
            else
            {
                items.Add(Pattern());
            }

            comma = TakeSign(",");
            if (!comma) break;
        }

        Need(closing);
        return (items, restAt, restName, comma);
    }

    private RustPattern ReadPattern()
    {
        var first = Now;

        switch (Now.Kind)
        {
            case RustTokenKind.Sign when TakeFirstOf("&"):
                TakeWord("mut");
                var referredTo = PatternNoEither();
                return new RustReferencePattern(SpanFrom(first), referredTo);

            case RustTokenKind.Sign when TakeSign("("):
                var (items, restAt, _, comma) = PatternItems(")");
                return items.Count == 1 && !comma && restAt == -1 ? items[0] : new RustTuplePattern(SpanFrom(first), items, restAt);

            case RustTokenKind.Sign when TakeSign("["):
                var (listed, rest, restName, _) = PatternItems("]");
                return new RustSlicePattern(SpanFrom(first), listed, rest) { RestName = restName };

            case RustTokenKind.Sign when IsSign("..=") || IsSign(".."):
                var holdsItsEnd = Take().Text == "..=";
                var last = PatternValue();
                return new RustRangePattern(SpanFrom(first), null, last, holdsItsEnd);

            case RustTokenKind.Sign when IsSign("::") || IsSign("<"):
                break;

            case RustTokenKind.Sign when IsSign("-"):
            case RustTokenKind.Whole or RustTokenKind.Real or RustTokenKind.Text or RustTokenKind.ByteText or RustTokenKind.Character or RustTokenKind.Byte:
                return RangeOr(first, PatternValue());

            case RustTokenKind.Name:
                break;

            default:
                throw Unexpected("a pattern");
        }

        if (TakeWord("_")) return new RustAnything(SpanFrom(first));
        if (IsWord("true") || IsWord("false"))
        {
            var truth = PatternValue();
            return new RustValuePattern(SpanFrom(first), truth);
        }

        if (TakeWord("box")) return PatternNoEither();
        if (IsWord("const") && IsSign(Ahead(), "{"))
        {
            _at++;
            var worked = Block();
            return new RustValuePattern(SpanFrom(first), worked);
        }

        if (Now.Kind == RustTokenKind.Name && Now.Text is "ref" or "mut")
        {
            var byReference = TakeWord("ref");
            var mutable = TakeWord("mut");
            var name = NeedName();
            var fits = TakeSign("@") ? PatternNoEither() : null;
            return new RustBinding(SpanFrom(first), name, byReference, mutable, fits);
        }

        if (Now.Kind == RustTokenKind.Name && !(Ahead().Kind == RustTokenKind.Sign && Ahead().Text is "::" or "(" or "{" or "!" or "..=" or ".." or "..."))
        {
            var name = Take().Text;
            var fits = TakeSign("@") ? PatternNoEither() : null;
            return new RustBinding(SpanFrom(first), name, false, false, fits);
        }

        var path = (RustPath)PathExpression();
        if (TakeSign("!"))
        {
            SkipBracketed();
            return new RustAnything(SpanFrom(first));
        }

        if (TakeSign("("))
        {
            var (within, restOf, _, _) = PatternItems(")");
            return new RustVariantPattern(SpanFrom(first), path.Words, within, restOf);
        }

        if (IsSign("{"))
        {
            _at++;
            var fields = new List<(string, RustPattern)>();
            while (!IsSign("}"))
            {
                Attributes();
                if (TakeSign("..")) break;
                fields.Add(FieldPattern());
                if (!TakeSign(",")) break;
            }

            Need("}");
            return new RustFieldsPattern(SpanFrom(first), path.Words, fields);
        }

        return RangeOr(first, path) is RustRangePattern range ? range : new RustPathPattern(SpanFrom(first), path.Words);
    }

    private (string Name, RustPattern Pattern) FieldPattern()
    {
        var first = Now;
        if (Now.Kind is RustTokenKind.Name or RustTokenKind.Whole && IsSign(Ahead(), ":"))
        {
            var field = Take().Text;
            _at++;
            return (field, Pattern());
        }

        var byReference = TakeWord("ref");
        var mutable = TakeWord("mut");
        var name = NeedName();
        return (name, new RustBinding(SpanFrom(first), name, byReference, mutable, null));
    }

    private RustPattern RangeOr(RustToken first, RustExpr low)
    {
        if (!(Now is { Kind: RustTokenKind.Sign, Text: "..=" or ".." or "..." })) return new RustValuePattern(SpanFrom(first), low);

        var holdsItsEnd = Take().Text != "..";
        var ends = Now.Kind is RustTokenKind.Whole or RustTokenKind.Real or RustTokenKind.Character or RustTokenKind.Byte || IsSign("-") ||
                   Now.Kind == RustTokenKind.Name && Now.Text != "if";
        var high = ends ? PatternValue() : null;
        return new RustRangePattern(SpanFrom(first), low, high, holdsItsEnd);
    }

    /// <summary>A number, text or character a pattern holds, with its minus sign, or a constant's path.</summary>
    private RustExpr PatternValue()
    {
        var first = Now;
        if (TakeSign("-"))
        {
            var value = PatternValue();
            return new RustUnary(SpanFrom(first), RustSign.Negate, value);
        }

        if (Now.Kind == RustTokenKind.Name && Now.Text is not ("true" or "false")) return PathExpression();
        return LiteralExpression();
    }
}
