using System.Text;
using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Frontends;

/// <summary>
/// The types a TypeScript file writes for its names, read where Node.js took them out: each is replaced by spaces, so what
/// was written after a name - <c>names: Set&lt;string&gt;</c>, <c>user?: User</c> - is still in the file at the same place.
/// </summary>
/// <remarks>
/// A type says what its writer means the name to hold; nothing checks it while the program runs. So it is used for what a
/// collection is and whether a value may be missing, and never to say that a test of the value is needless. A type this
/// does not follow - a conditional type, a mapped one, one worked out from another - says nothing.
/// </remarks>
internal sealed class TypeScriptTypes(IReadOnlyList<string> written, IReadOnlyList<string> withoutTypes)
{
    /// <summary>A type longer than this is not read: the one written for a name is a few words.</summary>
    private const int LongestType = 2_000;

    /// <summary>The type written straight after a token - a name, or the bracket that ends a function's parameters - or an unknown one.</summary>
    public IrType After(JsToken token)
    {
        var taken = TakenOutAfter(token.EndLine, token.EndColumn);
        var optional = taken.StartsWith('?');
        var rest = taken.TrimStart('?', '!').TrimStart();
        if (!rest.StartsWith(':')) return IrType.Unknown;

        var reader = new TypeReader(WithoutComments(rest[1..]));
        var type = reader.Read() is var read && !read.Nullable && !optional ? read with { SaidToBeThere = !reader.LeavesItOpen } : read;
        return optional ? type with { Name = type.IsUnknown ? AnyType : type.Name, Nullable = true, NothingIs = Either(type, NothingKind.Undefined) } : type;
    }

    /// <summary>Whether the writer says of a name where it is used that it is there: user! - or user as User, a type that has no nothing in it.</summary>
    public bool SaysItIsThere(JsToken name) => SaysItIsThere(TakenOutAfter(name.EndLine, name.EndColumn));

    /// <summary>The names used inside a template - `hello ${user!.name}` - that the writer says are there.</summary>
    public IEnumerable<string> SaidToBeThereWithin(JsToken template)
    {
        for (var line = template.Line; line <= template.EndLine && line <= withoutTypes.Count; line++)
        {
            var runs = withoutTypes[line - 1];
            var end = line == template.EndLine ? Math.Min(template.EndColumn, runs.Length) : runs.Length;
            var start = -1;
            for (var column = line == template.Line ? template.Column : 0; column < end; column++)
            {
                if (IsInAName(runs[column]))
                {
                    if (start < 0) start = column;
                    if (column + 1 < end && !IsInAName(runs[column + 1]) && SaysItIsThere(TakenOutAfter(line, column + 1))) yield return runs[start..(column + 1)];
                }
                else
                {
                    start = -1;
                }
            }
        }
    }

    private static bool IsInAName(char c) => char.IsLetterOrDigit(c) || c is '_' or '$';

    private static bool SaysItIsThere(string taken)
    {
        if (taken.StartsWith('!')) return true;
        return taken.StartsWith("as ", StringComparison.Ordinal) && taken != "as const" && !new TypeReader(taken[3..]).Read().Nullable;
    }

    /// <summary>A type with nothing left out of what it may hold: what a variable holds is followed from the values it is given.</summary>
    public static IrType Something(IrType type) => type.Name == AnyType ? IrType.Unknown : type with { Nullable = false, NothingIs = default };

    /// <summary>What a type that is not followed is called once it is known that the value may be missing.</summary>
    private const string AnyType = "any";

    private static NothingKind Either(IrType type, NothingKind also) => type.Nullable ? Nothings.Either(type.NothingIs, also) : also;

    /// <summary>What the file has from a place on where the JavaScript that runs has only spaces, up to the next thing that runs.</summary>
    private string TakenOutAfter(int fromLine, int column)
    {
        var taken = new StringBuilder();
        for (var line = fromLine - 1; line >= 0 && line < withoutTypes.Count && line < written.Count; line++, column = 0)
        {
            var runs = withoutTypes[line];
            for (; column < runs.Length; column++)
            {
                if (!JsLexer.IsSpace(runs[column]) || taken.Length > LongestType) return taken.ToString().Trim();
                if (column < written[line].Length) taken.Append(written[line][column]);
            }

            taken.Append('\n');
        }

        return taken.ToString().Trim();
    }

    /// <summary>A type without the comments written in it, whose words - "won't" - are not a type's.</summary>
    private static string WithoutComments(string written)
    {
        if (!written.Contains("//", StringComparison.Ordinal) && !written.Contains("/*", StringComparison.Ordinal)) return written;

        var type = new StringBuilder();
        for (var at = 0; at < written.Length; at++)
        {
            if (written[at] is '"' or '\'' or '`')
            {
                var end = written.IndexOf(written[at], at + 1);
                if (end < 0) end = written.Length - 1;
                type.Append(written, at, end - at + 1);
                at = end;
            }
            else if (written[at] == '/' && at + 1 < written.Length && written[at + 1] is '/' or '*')
            {
                var isALine = written[at + 1] == '/';
                var end = written.IndexOf(isALine ? "\n" : "*/", at + 2, StringComparison.Ordinal);
                type.Append(' ');
                at = end < 0 ? written.Length : isALine ? end : end + 1;
            }
            else
            {
                type.Append(written[at]);
            }
        }

        return type.ToString();
    }

    /// <summary>Reads one type as TypeScript writes it, as far as the analyses use it.</summary>
    private sealed class TypeReader(string text)
    {
        private int _at;
        private int _depth;

        /// <summary>Types inside one another deeper than this are not followed.</summary>
        private const int DeepestType = 40;

        /// <summary>Whether the type may be one that holds nothing though it does not say so: any, unknown, a type the caller chooses, or one not read.</summary>
        public bool LeavesItOpen { get; private set; }

        public IrType Read()
        {
            var type = Union();
            Space();

            // What is left over - `x is string`, `T extends U ? X : Y` - makes it another kind of type than the one read.
            if (type is not null && (_at >= text.Length || text[_at] is ';' or ',')) return type;
            LeavesItOpen = true;
            return IrType.Unknown;
        }

        /// <summary>T and TItem name a type the caller chooses, as they are written by custom; TextArea does not.</summary>
        private static bool IsChosenByTheCaller(string name) => name.Length == 1 || name[0] == 'T' && char.IsUpper(name[1]);

        private IrType? Union()
        {
            if (++_depth > DeepestType) return null;
            Eat('|');
            Eat('&');
            var parts = new List<IrType>();
            var joined = false;

            do
            {
                if (Postfixed() is not { } part) return null;
                if (Eat('&'))
                {
                    // An intersection has everything each of its parts has; which part gives what is not followed.
                    joined = true;
                    while (Postfixed() is not null && Eat('&')) { }
                    part = IrType.Named(AnyType);
                }

                parts.Add(part);
            }
            while (Eat('|'));

            _depth--;
            return joined && parts.Count == 1 ? IrType.Named(AnyType) : OneOf(parts);
        }

        /// <summary>What a value that may be any of these types is: its null and undefined apart from the rest.</summary>
        private static IrType OneOf(IReadOnlyList<IrType> parts)
        {
            var nothings = parts.Where(part => part.Name is "null" or "undefined" or "void")
                .Select(part => part.Name == "null" ? NothingKind.Null : NothingKind.Undefined)
                .Concat(parts.Where(part => part.Nullable).Select(part => part.NothingIs)).ToList();
            var somethings = parts.Where(part => part.Name is not ("null" or "undefined" or "void")).ToList();
            if (somethings.Count == 0) return parts.Count == 1 ? IrType.Unknown : IrType.Unknown with { Name = AnyType };

            var first = somethings[0] with { Nullable = false, NothingIs = default };
            var alike = somethings.All(part => (part with { Nullable = false, NothingIs = default }).ToString() == first.ToString());
            var type = alike ? first : IrType.Named(AnyType);
            if (nothings.Count == 0) return type.Name == AnyType ? IrType.Unknown : type;

            return type with
            {
                Name = type.IsUnknown ? AnyType : type.Name,
                Nullable = true,
                NothingIs = nothings.Aggregate(Nothings.Either),
            };
        }

        /// <summary>A type and what follows it: string[] is an array, and User["name"] a part of a type, which is not followed.</summary>
        private IrType? Postfixed()
        {
            if (Primary() is not { } type) return null;

            while (Eat('['))
            {
                if (Eat(']'))
                {
                    type = new IrType("array", [type]);
                    continue;
                }

                if (!SkipTo(']')) return null;
                LeavesItOpen = true;
                type = IrType.Unknown;
            }

            return type;
        }

        private IrType? Primary()
        {
            Space();
            if (_at >= text.Length) return null;

            switch (text[_at])
            {
                case '(':
                    // (string | null)[] groups a type; (name: string) => void is a function's.
                    var opened = _at++;
                    if (!SkipTo(')')) return null;
                    var closed = _at;
                    if (EatArrow()) return Union() is null ? null : IrType.Named(FunctionType);
                    return new TypeReader(text[(opened + 1)..(closed - 1)]).Read();

                case '{':
                    _at++;
                    return SkipTo('}') ? IrType.Named("object") : null;

                case '[':
                    _at++;
                    return SkipTo(']') ? IrType.Named("array") : null;

                case '"' or '\'' or '`':
                    return SkipText() ? IrType.Named("string") : null;

                case '-' or (>= '0' and <= '9'):
                    while (_at < text.Length && (char.IsLetterOrDigit(text[_at]) || text[_at] is '-' or '.' or '_')) _at++;
                    return IrType.Unknown;

                case '<':
                    // <T>(value: T) => T: a function that names types of its own.
                    _at++;
                    return SkipTo('>') ? Primary() : null;
            }

            var name = Word();
            switch (name)
            {
                case "":
                    return null;
                case "readonly":
                    return Postfixed();
                case "keyof" or "typeof" or "unique" or "infer" or "asserts" or "new" or "abstract":
                    return null;
            }

            // A name after a dot is one of a module's: Express.Request.
            while (_at < text.Length && text[_at] == '.')
            {
                _at++;
                name = Word();
            }

            var arguments = new List<IrType>();
            if (Eat('<'))
            {
                do
                {
                    if (Union() is not { } argument) return null;
                    arguments.Add(argument);
                }
                while (Eat(','));

                if (!Eat('>')) return null;
            }

            LeavesItOpen |= name is "any" or "unknown" || IsChosenByTheCaller(name);
            return name switch
            {
                "Array" or "ReadonlyArray" => new IrType("array", arguments),
                "Set" or "ReadonlySet" => new IrType("Set", arguments),
                "Map" or "ReadonlyMap" => new IrType("Map", arguments),
                "string" or "String" => IrType.Named("string"),
                "null" or "undefined" or "void" => IrType.Named(name),

                // A number is worked out from how it is used, as in JavaScript, where every number is of one kind.
                "any" or "unknown" or "never" or "number" or "bigint" or "boolean" or "symbol" or "this" or "true" or "false" => IrType.Unknown,
                _ => MeansACollectionElsewhere.Contains(name) ? IrType.Named(AnyType) : new IrType(name, arguments),
            };
        }

        /// <summary>
        /// Names the analyses know as another language's own types - Java's Stack, C#'s Dictionary - which in TypeScript are a
        /// program's or a package's, and may be anything.
        /// </summary>
        private static readonly IReadOnlySet<string> MeansACollectionElsewhere = new HashSet<string>(StringComparer.Ordinal)
        {
            "List", "ArrayList", "LinkedList", "IList", "ICollection", "Collection", "Deque", "ArrayDeque", "Stack", "Queue", "Vector", "ImmutableList",
            "HashSet", "LinkedHashSet", "TreeSet", "SortedSet", "EnumSet", "ISet", "HashMap", "LinkedHashMap", "TreeMap", "Hashtable", "Dictionary",
            "IDictionary", "SortedDictionary", "Counter", "OrderedDict", "Integer", "Long", "Short", "Byte", "Character", "Double", "Float", "Single", "Decimal",
            "Boolean", "list", "dict", "set", "tuple", "array", "range", "str", "int", "long", "short", "byte", "char", "float", "double", "decimal", "bool", "None",
        };

        /// <summary>What a function type is called: never "function", which is what a function's own declaration is.</summary>
        private const string FunctionType = "Function";

        private string Word()
        {
            Space();
            var start = _at;
            while (_at < text.Length && (char.IsLetterOrDigit(text[_at]) || text[_at] is '_' or '$')) _at++;
            return text[start.._at];
        }

        private bool Eat(char what)
        {
            Space();
            if (_at >= text.Length || text[_at] != what) return false;
            _at++;
            return true;
        }

        private bool EatArrow()
        {
            Space();
            if (_at + 1 >= text.Length || text[_at] != '=' || text[_at + 1] != '>') return false;
            _at += 2;
            return true;
        }

        private void Space()
        {
            while (_at < text.Length && JsLexer.IsSpace(text[_at])) _at++;
        }

        private bool SkipText()
        {
            var quote = text[_at++];
            while (_at < text.Length && text[_at] != quote) _at += text[_at] == '\\' ? 2 : 1;
            return _at++ < text.Length;
        }

        /// <summary>Goes past the bracket that closes the one just passed; false when there is none.</summary>
        private bool SkipTo(char closing)
        {
            for (var open = 1; _at < text.Length;)
            {
                var next = text[_at];
                if (next is '"' or '\'' or '`')
                {
                    if (!SkipText()) return false;
                    continue;
                }

                _at++;
                if (next == '=' && _at < text.Length && text[_at] == '>') _at++;
                else if (next is '(' or '[' or '{' or '<') open++;
                else if (next is ')' or ']' or '}' or '>' && --open == 0) return next == closing;
            }

            return false;
        }
    }
}
