namespace FixFinder.Core.Analysis.Frontends;

/// <summary>What the code a macro stands for begins, that the statement after it goes on with: #define EACH(i, n) for (i = 0; i &lt; n; i++).</summary>
internal enum MacroBegins { Nothing, ALoop, ACondition }

/// <summary>What using a macro does, beyond working its arguments out.</summary>
/// <param name="Sets">The places of the arguments it gives a value.</param>
/// <param name="SetsUnseen">What it gives a value without being given it: count, for #define RESET() (count = 0).</param>
/// <param name="Leaves">Whether it can leave the function, or stop the program.</param>
/// <param name="Breaks">Whether it can leave the loop it is used in, or go on with the next turn of it.</param>
/// <param name="Chooses">"min" or "max", where it gives back the smaller or the larger of its two arguments; null for anything else.</param>
internal sealed record MacroEffect(IReadOnlySet<int> Sets, IReadOnlySet<string> SetsUnseen, bool Leaves, bool Breaks, MacroBegins Begins, string? Chooses)
{
    public bool OnlyGivesAValue => Sets.Count == 0 && SetsUnseen.Count == 0 && !Leaves && !Breaks && Begins == MacroBegins.Nothing;

    /// <summary>What it reads without being given it: width and height, for #define AREA (width * height).</summary>
    public IReadOnlySet<string> ReadsUnseen { get; init; } = new HashSet<string>();

    /// <summary>The labels it can go to: cleanup, for #define CHECK(test) if (!(test)) goto cleanup.</summary>
    public IReadOnlySet<string> GoesTo { get; init; } = new HashSet<string>();
}

/// <summary>
/// The macros a C or C++ file defines that are more than a constant, and what each does to the code that uses it. SWAP(a, b) looks like a
/// call, which could change neither, and its text says it changes both; so what one does is read from its text.
/// </summary>
/// <remarks>
/// A macro is not put in place of its name: what is said of a line is said of the line as it is written. One that is used and not defined
/// in the file is told by its name - capitals are what C programs keep for macros - and may do anything a macro can to what it is given.
/// </remarks>
internal sealed class CMacros(bool cpp)
{
    private sealed record Definition(IReadOnlyList<string> Parameters, IReadOnlyList<CToken> Body);

    private static readonly IReadOnlySet<int> Every = Enumerable.Range(0, 32).ToHashSet();
    private static readonly IReadOnlySet<string> None = new HashSet<string>();

    /// <summary>What a macro whose text is not in the file may do.</summary>
    private static readonly MacroEffect Unknown = new(Every, None, Leaves: true, Breaks: false, MacroBegins.Nothing, Chooses: null);

    private static readonly HashSet<string> Assigning = new(StringComparer.Ordinal) { "=", "+=", "-=", "*=", "/=", "%=", "&=", "|=", "^=", "<<=", ">>=", "++", "--" };

    private static readonly HashSet<string> Leaving = new(StringComparer.Ordinal)
    {
        "return", "goto", "throw", "exit", "_Exit", "quick_exit", "abort", "longjmp", "terminate", "assert",
    };

    /// <summary>Macros of C's own headers, and of the systems it is used on, that read what they are given and do no more.</summary>
    private static readonly HashSet<string> OnlyRead = new(StringComparer.Ordinal)
    {
        "INT8_C", "INT16_C", "INT32_C", "INT64_C", "INTMAX_C", "UINT8_C", "UINT16_C", "UINT32_C", "UINT64_C", "UINTMAX_C",
        "WIFEXITED", "WEXITSTATUS", "WIFSIGNALED", "WTERMSIG", "WIFSTOPPED", "WSTOPSIG", "WIFCONTINUED", "WCOREDUMP",
        "S_ISREG", "S_ISDIR", "S_ISCHR", "S_ISBLK", "S_ISFIFO", "S_ISLNK", "S_ISSOCK", "FD_SET", "FD_CLR", "FD_ISSET", "FD_ZERO",
        "MAKEWORD", "MAKELONG", "LOWORD", "HIWORD", "LOBYTE", "HIBYTE", "ARRAYSIZE", "ARRAY_SIZE",
    };

    private readonly Dictionary<string, List<Definition>> _defined = new(StringComparer.Ordinal);
    private readonly Dictionary<string, MacroEffect> _known = new(StringComparer.Ordinal);

    public void Define(string name, IReadOnlyList<string> parameters, IReadOnlyList<CToken> body)
    {
        if (!_defined.TryGetValue(name, out var definitions)) _defined[name] = definitions = [];
        definitions.Add(new Definition(parameters, body));
        _known.Clear();
    }

    public bool Defines(string name) => _defined.ContainsKey(name);

    /// <summary>What a name used as a macro does; null for one the file does not define and whose name is not a macro's.</summary>
    public MacroEffect? Of(string name)
    {
        if (_known.TryGetValue(name, out var known)) return known;
        if (!_defined.TryGetValue(name, out var definitions))
            return !IsNamedAsOne(name) ? null
                : OnlyRead.Contains(name) ? Unknown with { Sets = new HashSet<int>(), Leaves = false }
                : name is "MIN" or "MAX" ? Unknown with { Sets = new HashSet<int>(), Leaves = false, Chooses = name.ToLowerInvariant() }
                : Unknown;

        // One that uses itself is not put in place again there: C leaves the name as it is.
        _known[name] = new MacroEffect(new HashSet<int>(), None, false, false, MacroBegins.Nothing, null);
        var effects = definitions.Select(EffectOf).ToList();
        return _known[name] = effects.Aggregate((one, other) => new MacroEffect(
            one.Sets.Union(other.Sets).ToHashSet(), one.SetsUnseen.Union(other.SetsUnseen).ToHashSet(StringComparer.Ordinal), one.Leaves || other.Leaves, one.Breaks || other.Breaks,
            one.Begins == MacroBegins.Nothing ? other.Begins : one.Begins, one.Chooses == other.Chooses ? one.Chooses : null)
        {
            ReadsUnseen = one.ReadsUnseen.Union(other.ReadsUnseen).ToHashSet(StringComparer.Ordinal), GoesTo = one.GoesTo.Union(other.GoesTo).ToHashSet(StringComparer.Ordinal),
        });
    }

    /// <summary>What code that is not read does to the function around it, as a macro used there would: that of a way through an #if that was not taken.</summary>
    public MacroEffect OfCode(IReadOnlyList<CToken> code) => EffectOf(new Definition([], code));

    /// <summary>Whether a name is written as macros are: in capitals, or as one that checks something and may not go on.</summary>
    private static bool IsNamedAsOne(string name) =>
        name.Count(char.IsAsciiLetterUpper) > 1 && !name.Any(char.IsAsciiLetterLower) ||
        name != "assert" && (name.Contains("assert", StringComparison.Ordinal) || name.Contains("return_if", StringComparison.Ordinal) || name.Contains("return_val_if", StringComparison.Ordinal));

    private MacroEffect EffectOf(Definition definition)
    {
        var body = definition.Body;
        var sets = new HashSet<int>();
        var unseen = new HashSet<string>(StringComparer.Ordinal);
        var read = new HashSet<string>(StringComparer.Ordinal);
        var goesTo = new HashSet<string>(StringComparer.Ordinal);
        var (leaves, breaks) = (false, false);
        var hasALoop = body.Any(token => token.Text is "for" or "while" or "do" or "switch");

        // name ## _count makes a name that is in neither the macro nor what it is given.
        if (body.Zip(body.Skip(1)).Any(pair => pair is { First.Text: "#", Second.Text: "#" })) sets.UnionWith(Every);

        for (var at = 0; at < body.Count; at++)
        {
            var token = body[at];
            leaves |= Leaving.Contains(token.Text) && token.Kind is CTokenKind.Identifier or CTokenKind.Keyword;
            breaks |= !hasALoop && token is { Kind: CTokenKind.Keyword, Text: "break" or "continue" };
            if (token.Kind != CTokenKind.Identifier || at > 0 && body[at - 1].Text is "." or "->") continue;
            if (at > 0 && body[at - 1] is { Kind: CTokenKind.Keyword, Text: "goto" })
            {
                goesTo.Add(token.Text);
                continue;
            }

            var place = definition.Parameters.ToList().IndexOf(token.Text);
            if (IsGivenAValue(body, at))
            {
                if (place >= 0) sets.Add(place);
                else unseen.Add(token.Text);
            }

            if (place < 0) read.Add(token.Text);
            if (place < 0 && Of(token.Text) is { } inner)
            {
                unseen.UnionWith(inner.SetsUnseen);
                read.UnionWith(inner.ReadsUnseen);
                goesTo.UnionWith(inner.GoesTo);
                leaves |= inner.Leaves;
                breaks |= inner.Breaks && !hasALoop;
            }
        }

        return new MacroEffect(sets, unseen, leaves, breaks, BeginsOf(body), Chosen(definition)) { ReadsUnseen = read, GoesTo = goesTo };
    }

    /// <summary>Whether what stands at a place in a macro's text is given a value there - it, a field of it, or what it points at.</summary>
    private bool IsGivenAValue(IReadOnlyList<CToken> body, int at)
    {
        string Text(int place) => place >= 0 && place < body.Count && body[place].Kind is CTokenKind.Punctuator or CTokenKind.Keyword ? body[place].Text : "";

        var (first, last) = (at, at);
        while (true)
        {
            if (Text(first - 1) == "(" && Text(last + 1) == ")" && !IsCalled(body, first - 1))
            {
                (first, last) = (first - 1, last + 1);
                continue;
            }

            if (Text(last + 1) is "." or "->" && last + 2 < body.Count)
            {
                last += 2;
                continue;
            }

            if (Text(last + 1) == "[" && Closing(body, last + 1) is { } closing)
            {
                last = closing;
                continue;
            }

            if (Text(first - 1) == "*" && !EndsAValue(body, first - 2))
            {
                first--;
                continue;
            }

            break;
        }

        if (Assigning.Contains(Text(last + 1)) || Text(first - 1) is "++" or "--" || Text(first - 1) == "&" && !EndsAValue(body, first - 2)) return true;

        // Handed on to another macro, which may set it; or in C++ to a function, which may take it by reference.
        if (Text(first - 1) is not ("(" or ",") || Text(last + 1) is not (")" or ",")) return false;
        var (opening, place, depth) = (first - 1, 0, 0);
        for (; opening >= 0; opening--)
        {
            if (Text(opening) == ")") depth++;
            else if (Text(opening) == "(" && depth-- == 0) break;
            else if (Text(opening) == "," && depth == 0) place++;
        }

        if (opening < 1 || body[opening - 1] is not { Kind: CTokenKind.Identifier, Text: var called }) return false;
        return Of(called) is { } effect ? effect.Sets.Contains(place) : cpp && !CppReferenceArguments.LeavesAlone(called);
    }

    private static bool IsCalled(IReadOnlyList<CToken> body, int opening) => opening > 0 && body[opening - 1].Kind is CTokenKind.Identifier or CTokenKind.Keyword;

    private static bool EndsAValue(IReadOnlyList<CToken> body, int at) =>
        at >= 0 && (body[at].Kind is CTokenKind.Identifier or CTokenKind.Number or CTokenKind.Text or CTokenKind.Character || body[at].Text is ")" or "]");

    private static int? Closing(IReadOnlyList<CToken> body, int opening)
    {
        var depth = 0;
        for (var at = opening; at < body.Count; at++)
        {
            if (body[at].Text is "(" or "[") depth++;
            else if (body[at].Text is ")" or "]" && --depth == 0) return at;
        }

        return null;
    }

    /// <summary>What a macro's text leaves begun: one that ends with the brackets of a for, a while or an if, or with else.</summary>
    private static MacroBegins BeginsOf(IReadOnlyList<CToken> body)
    {
        if (body.Count == 0) return MacroBegins.Nothing;
        if (body[^1].Text == "else") return MacroBegins.ACondition;
        for (var at = 0; at < body.Count - 1; at++)
        {
            if (body[at] is not { Kind: CTokenKind.Keyword, Text: "for" or "while" or "if" or "switch" } || body[at + 1].Text != "(" || Closing(body, at + 1) != body.Count - 1) continue;
            if (body[at].Text == "if") return MacroBegins.ACondition;
            return body[at].Text == "while" && body.Any(token => token.Text == "do") ? MacroBegins.Nothing : MacroBegins.ALoop;
        }

        return MacroBegins.Nothing;
    }

    /// <summary>"min" for (a) &lt; (b) ? (a) : (b), and "max" for the other way round.</summary>
    private static string? Chosen(Definition definition)
    {
        if (definition.Parameters is not [var one, var other]) return null;
        var written = definition.Body.Where(token => token.Text is not ("(" or ")")).Select(token => token.Text).ToList();
        if (written is not [var left, "<" or "<=" or ">" or ">=", var right, "?", var whenTrue, ":", var whenFalse]) return null;
        if (!(left == one && right == other || left == other && right == one) || !(whenTrue == left && whenFalse == right || whenTrue == right && whenFalse == left)) return null;
        return written[1][0] == '<' == (whenTrue == left) ? "min" : "max";
    }
}
