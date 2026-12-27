using System.Text.RegularExpressions;

namespace FixFinder.Core.Analysis.Dynamic;

/// <summary>An Erlang module's lines, read into tokens - text, quoted atoms and comments blanked first - and its functions' clauses.</summary>
internal sealed partial class ErlangModule
{
    /// <summary>An = of a body: its first token, the =, where it ends, and the comma after it - or -1 when it is the last of its body.</summary>
    public sealed record MatchExpression(int Start, int EqualsSign, int End, int Comma);

    /// <param name="First">The token of its name.</param>
    /// <param name="Arrow">The token of the -> its body starts after.</param>
    /// <param name="End">The token after its body: the ; or the . that ends it.</param>
    public sealed record Clause(string Name, int Arity, int First, int Arrow, int End, IReadOnlyList<(int Start, int End)> Parameters);

    public sealed record Function(string Name, int Arity, IReadOnlyList<Clause> Clauses);

    /// <summary>A value a function gives back, its tokens from <paramref name="Start"/> to before <paramref name="End"/>, on one line.</summary>
    public sealed record TailSite(int Start, int End);

    /// <summary>A call of the program's own function: its name token, the token after its ), its name and how many arguments.</summary>
    public sealed record OwnCall(int Start, int End, string Name, int Arity);

    private enum Kind { Variable, Word, Number, Symbol, Quote, EndDot }

    private sealed record Token(Kind Kind, string Text, int Line, int Start, int End);

    private static readonly string[] LongSymbols = ["=:=", "=/=", "...", "->", "<-", "<=", "=>", ":=", "==", "/=", "=<", ">=", "++", "--", "||", "<<", ">>", "::", "?="];

    private readonly IReadOnlyList<string> _lines;
    private readonly IReadOnlyList<string> _masked;
    private readonly List<Token> _tokens;
    private readonly int[] _depth;
    private readonly int[] _match;
    private readonly bool[] _inFun;

    public ErlangModule(IReadOnlyList<string> lines, IReadOnlyList<string> masked)
    {
        _lines = lines;
        _masked = masked;
        _tokens = Tokenize(masked);
        _depth = new int[_tokens.Count];
        _match = Enumerable.Repeat(-1, _tokens.Count).ToArray();
        _inFun = new bool[_tokens.Count];
        Nest();
        Clauses = ClausesOf();
        Name = ModuleName().Match(string.Join("\n", masked)) is { Success: true } named ? named.Groups["name"].Value : null;
    }

    public IReadOnlyList<Clause> Clauses { get; }

    /// <summary>The name -module gives it.</summary>
    public string? Name { get; }

    [GeneratedRegex(@"^[ \t]*-module\(\s*(?<name>[a-z][\w@]*)\s*\)", RegexOptions.Multiline)]
    private static partial Regex ModuleName();

    public string Masked(int line) => line >= 1 && line <= _masked.Count ? _masked[line - 1] : "";

    public string Text(int line) => line >= 1 && line <= _lines.Count ? _lines[line - 1].Trim() : "";

    public int LineOf(int token) => _tokens[token].Line;

    public int StartOf(int token) => _tokens[token].Start;

    public int EndOf(int token) => _tokens[token].End;

    /// <summary>The code from token <paramref name="start"/> to before <paramref name="end"/>, as written - null when it runs over more than one line.</summary>
    public string? Written(int start, int end) =>
        end > start && _tokens[start].Line == _tokens[end - 1].Line ? _lines[_tokens[start].Line - 1][_tokens[start].Start.._tokens[end - 1].End] : null;

    public int? FirstTokenOn(int line)
    {
        var index = _tokens.FindIndex(token => token.Line == line);
        return index < 0 ? null : index;
    }

    public Clause? ClauseAround(int line) =>
        Clauses.FirstOrDefault(clause => _tokens[clause.First].Line <= line && line <= _tokens[clause.End - 1].Line);

    public Function? FunctionNamed(string name, int arity) =>
        Clauses.Where(clause => clause.Name == name && clause.Arity == arity).ToList() is { Count: > 0 } clauses ? new Function(name, arity, clauses) : null;

    /// <summary>
    /// The functions whose clauses can be given another name: every clause of one read, written one after another, and no other
    /// form of the module a function of the same name and number of parameters - as an -ifdef and its -else can each have one,
    /// of which only one is the program's. One that asks its own name with ?FUNCTION_NAME would be told the other.
    /// </summary>
    public IReadOnlyList<Function> RenamableFunctions()
    {
        var functions = new List<Function>();
        var clauses = new List<Clause>();

        foreach (var clause in Clauses)
        {
            clauses.Add(clause);
            if (clause.End < _tokens.Count && _tokens[clause.End].Kind != Kind.EndDot) continue;
            if (clause.End < _tokens.Count) functions.Add(new Function(clause.Name, clause.Arity, clauses));
            clauses = [];
        }

        return
        [
            .. functions
                .GroupBy(function => (function.Name, function.Arity))
                .Where(sameName => sameName.Count() == 1)
                .Select(sameName => sameName.Single())
                .Where(function => function.Clauses.All(clause => clause.Name == function.Name && clause.Arity == function.Arity && !AsksItsName(clause))),
        ];
    }

    private bool AsksItsName(Clause clause) => HasVariable(clause.Arrow + 1, clause.End, "FUNCTION_NAME");

    /// <summary>The atom alone between two tokens - undefined - or null when something else, or more, is there.</summary>
    public string? AtomAlone(int start, int end) => end == start + 1 && _tokens[start].Kind == Kind.Word ? _tokens[start].Text : null;

    public bool IsATuple(int start, int end) => _tokens[start] is { Kind: Kind.Symbol, Text: "{" } && _match[start] == end - 1;

    /// <summary>
    /// Where the clause's body ends, that can be read: its last expression - or, for a case, an if, a receive, a try or a begin,
    /// where each of its bodies ends. Pattern = value gives back the value, which is not read further, and neither is a maybe.
    /// </summary>
    public IReadOnlyList<(int Start, int End)> EndsOf(Clause clause)
    {
        var ends = new List<(int Start, int End)>();
        AddEnds(clause.Arrow + 1, clause.End);
        return ends;

        void AddEnds(int start, int end)
        {
            if (Expressions(start, end) is not { Count: > 0 } expressions) return;

            var (from, to) = expressions[^1];
            var isOneBlock = _match[from] == to - 1;
            if (isOneBlock && _tokens[from] is { Kind: Kind.Symbol, Text: "(" }) AddEnds(from + 1, to - 1);
            else if (isOneBlock && _tokens[from] is { Kind: Kind.Word, Text: "case" or "if" or "begin" or "receive" or "try" })
                foreach (var (bodyStart, bodyEnd) in BodiesOf(from)) AddEnds(bodyStart, bodyEnd);
            else if (!(isOneBlock && _tokens[from] is { Kind: Kind.Word, Text: "maybe" }) && Find(from, to, "=", _depth[from]) < 0) ends.Add((from, to));
        }
    }

    /// <summary>Every body whose value a block can give: a case's or an if's clauses, a begin's, a receive's and what its after does, a try's and its catches.</summary>
    private IEnumerable<(int Start, int End)> BodiesOf(int opener)
    {
        if (_tokens[opener].Text is not ("receive" or "try")) return BranchBodies(opener);

        var close = _match[opener];
        var level = _depth[opener] + 1;
        int FirstOf(string word) => Find(opener + 1, close, word, level) is var at and >= 0 ? at : close;
        var (of, caught, after) = (FirstOf("of"), FirstOf("catch"), FirstOf("after"));

        // What a try's after does is done whatever the try gives, and is not given back; a receive's is what it gives when nothing comes.
        return _tokens[opener].Text == "receive"
            ? ClauseBodies(opener + 1, after, level).Concat(ClauseBodies(after + 1, close, level))
            : (of < close ? ClauseBodies(of + 1, Math.Min(caught, after), level) : [(opener + 1, Math.Min(caught, after))]).Concat(ClauseBodies(caught + 1, after, level));
    }

    /// <summary>What follows the -&gt; of each clause between two tokens, pattern -&gt; body, parted by ;.</summary>
    private IEnumerable<(int Start, int End)> ClauseBodies(int start, int end, int level)
    {
        foreach (var (clauseStart, clauseEnd) in Split(start, end, ";", level))
            if (Find(clauseStart, clauseEnd, "->", level) is var arrow and >= 0) yield return (arrow + 1, clauseEnd);
    }

    /// <summary>The variable alone between two tokens, or null when there is more there.</summary>
    public string? VariableAlone(int start, int end) =>
        end == start + 1 && _tokens[start].Kind == Kind.Variable ? _tokens[start].Text : null;

    public bool HasVariable(int start, int end, string variable)
    {
        for (var index = start; index < end; index++)
            if (_tokens[index].Kind == Kind.Variable && _tokens[index].Text == variable) return true;
        return false;
    }

    /// <summary>
    /// A call alone between two tokens - <c>proplists:get_value(bonus, Options)</c> - its function as written, with its
    /// module, and each argument as written; null for anything else, or an argument over more than one line.
    /// </summary>
    public (string Function, List<string> Arguments)? CallAlone(int start, int end)
    {
        var name = start + 2 < end && _tokens[start].Kind == Kind.Word && _tokens[start + 1].Text == ":" && _tokens[start + 2].Kind == Kind.Word
            ? start + 2
            : start;
        if (_tokens[start].Kind != Kind.Word || name + 1 >= end || _tokens[name + 1].Text != "(" || _match[name + 1] != end - 1) return null;

        var arguments = name + 2 == end - 1 ? [] : Split(name + 2, end - 1, ",", _depth[name + 1] + 1).Select(part => Written(part.Start, part.End)).ToList();
        if (arguments.Any(argument => argument is null)) return null;
        return (name == start ? _tokens[start].Text : $"{_tokens[start].Text}:{_tokens[name].Text}", arguments.OfType<string>().ToList());
    }

    /// <summary>The program's own function called alone between two tokens, and how many arguments it is given.</summary>
    public (string Name, int Arity)? OwnCallAlone(int start, int end) =>
        OwnCallAt(start) is { } call && call.End == end ? (call.Name, call.Arity) : null;

    /// <summary>The Erlang/OTP calls that can give an atom back for nothing found, by name and number of arguments.</summary>
    private static readonly IReadOnlySet<string> GivingNothing = new HashSet<string>(StringComparer.Ordinal)
    {
        "proplists:get_value/2", "proplists:get_value/3", "proplists:lookup/2", "lists:keyfind/3", "lists:keysearch/3", "lists:search/2",
        "maps:find/2", "maps:get/3", "dict:find/2", "orddict:find/2", "gb_trees:lookup/2", "application:get_env/2", "application:get_env/3",
        "get/1", "erlang:get/1",
    };

    /// <summary>Whether the line calls one of Erlang/OTP's functions that give an atom back for nothing found - so the value on the line may be theirs.</summary>
    public bool CallsLibraryThatGivesNothing(int line)
    {
        for (var index = 0; index + 1 < _tokens.Count; index++)
        {
            if (_tokens[index].Line != line || _tokens[index].Kind != Kind.Word || _tokens[index + 1].Text != "(" || _match[index + 1] < 0) continue;

            var remote = index >= 2 && _tokens[index - 1].Text == ":" && _tokens[index - 2].Kind == Kind.Word;
            if (!remote && index > 0 && _tokens[index - 1].Text is ":" or "fun" or "?" or "#") continue;

            var close = _match[index + 1];
            var arity = close == index + 2 ? 0 : Split(index + 2, close, ",", _depth[index + 1] + 1).Count;
            var name = remote ? $"{_tokens[index - 2].Text}:{_tokens[index].Text}" : _tokens[index].Text;
            if (GivingNothing.Contains($"{name}/{arity}")) return true;
        }

        return false;
    }

    /// <summary>Whether a call of the function can end up calling it again.</summary>
    public bool CallsItself(string function) =>
        Clauses.Where(clause => clause.Name == function)
            .Any(clause => OwnCallsBetween(clause, 0, int.MaxValue).Any(called => Reaches(called, function)));

    /// <summary>Whether the line calls the function named, as the program's own.</summary>
    public bool CallsOn(int line, string function) =>
        Regex.IsMatch(Masked(line), $@"(?<![\w:@']){Regex.Escape(function)}\s*\(");

    /// <summary>The variables the line uses in the clause - not those an = on it gives a value, nor a fun's own.</summary>
    public List<string> VariablesOn(int line, Clause clause, IReadOnlyList<MatchExpression> matches)
    {
        var patterns = matches.Where(match => _tokens[match.Start].Line == line).ToList();
        var found = new List<string>();

        for (var index = clause.Arrow + 1; index < clause.End; index++)
        {
            var token = _tokens[index];
            if (token.Line != line || token.Kind != Kind.Variable || token.Text == "_" || _inFun[index]) continue;
            if (patterns.Any(match => match.Start <= index && index < match.EqualsSign)) continue;
            if (!found.Contains(token.Text)) found.Add(token.Text);
        }

        return found;
    }

    /// <summary>Where the variable first appears in the clause, outside the funs in it, before the line it is used on - or -1.</summary>
    public int FirstOccurrence(string variable, Clause clause, int before)
    {
        for (var index = clause.First; index < before && index < clause.End; index++)
        {
            if (_tokens[index].Kind == Kind.Word && _tokens[index].Text == "fun" && _match[index] > index)
            {
                index = _match[index];
                continue;
            }

            if (_tokens[index].Kind == Kind.Variable && _tokens[index].Text == variable) return index;
        }

        return -1;
    }

    /// <summary>Every = that begins an expression of the clause's body, or of a body of a case, an if or a begin in it.</summary>
    public IReadOnlyList<MatchExpression> MatchesIn(Clause clause)
    {
        var found = new List<MatchExpression>();
        Walk(clause.Arrow + 1, clause.End);
        return found;

        void Walk(int start, int end)
        {
            foreach (var (from, to) in Expressions(start, end))
            {
                for (var index = from; index < to; index++)
                {
                    if (_depth[index] != _depth[from] || _tokens[index] is not { Kind: Kind.Symbol, Text: "=" }) continue;
                    found.Add(new MatchExpression(from, index, to, to < end && _tokens[to].Text == "," ? to : -1));
                    break;
                }

                for (var index = from; index < to; index++)
                {
                    if (_match[index] <= index) continue;
                    if (_tokens[index] is { Kind: Kind.Word, Text: "case" or "if" or "begin" })
                    {
                        foreach (var (bodyStart, bodyEnd) in BranchBodies(index)) Walk(bodyStart, bodyEnd);
                        index = _match[index];
                    }
                    else if (_tokens[index] is { Kind: Kind.Word, Text: "fun" or "receive" or "try" or "maybe" })
                    {
                        index = _match[index];
                    }
                }
            }
        }
    }

    /// <summary>The calls of the program's own functions on the line, in the clause.</summary>
    public List<OwnCall> OwnCallsOn(int line, Clause clause)
    {
        var calls = new List<OwnCall>();
        for (var index = clause.Arrow + 1; index < clause.End; index++)
            if (_tokens[index].Line == line && OwnCallAt(index) is { } call) calls.Add(call);
        return calls;
    }

    /// <summary>The names of the program's own functions the clause calls on the lines from <paramref name="from"/> to <paramref name="to"/>.</summary>
    public IEnumerable<string> OwnCallsBetween(Clause clause, int from, int to)
    {
        for (var index = clause.Arrow + 1; index < clause.End; index++)
            if (_tokens[index].Line >= from && _tokens[index].Line <= to && OwnCallAt(index) is { } call) yield return call.Name;
    }

    /// <summary>Whether a call of <paramref name="from"/> can end up calling <paramref name="target"/> - itself or through the program's other functions.</summary>
    public bool Reaches(string from, string target)
    {
        var seen = new HashSet<string>();
        var waiting = new Queue<string>([from]);

        while (waiting.TryDequeue(out var name))
        {
            if (name == target) return true;
            if (!seen.Add(name)) continue;
            foreach (var clause in Clauses.Where(clause => clause.Name == name))
                for (var index = clause.Arrow + 1; index < clause.End; index++)
                    if (OwnCallAt(index) is { } call) waiting.Enqueue(call.Name);
        }

        return false;
    }

    private OwnCall? OwnCallAt(int index)
    {
        if (_tokens[index].Kind != Kind.Word || index + 1 >= _tokens.Count || _tokens[index + 1].Text != "(" || _match[index + 1] < 0) return null;
        if (index > 0 && _tokens[index - 1].Text is ":" or "fun" or "?" or "#") return null;
        if (!Clauses.Any(clause => clause.Name == _tokens[index].Text)) return null;

        var close = _match[index + 1];
        var arity = close == index + 2 ? 0 : Split(index + 2, close, ",", _depth[index + 1] + 1).Count;
        return new OwnCall(index, close + 1, _tokens[index].Text, arity);
    }

    /// <summary>
    /// Every value the function gives back, each on one line: the last expression of each clause - or each branch's, when it
    /// is a case, an if or a begin - and null when one of them cannot be marked, so the last one the copy prints is the one
    /// the call gave back.
    /// </summary>
    public IReadOnlyList<TailSite>? TailSites(Function function)
    {
        var sites = new List<TailSite>();
        foreach (var clause in function.Clauses)
            if (!AddTails(clause.Arrow + 1, clause.End, sites)) return null;
        return sites;
    }

    private bool AddTails(int start, int end, List<TailSite> sites)
    {
        if (Expressions(start, end) is not { Count: > 0 } expressions) return false;

        var (from, to) = expressions[^1];
        if (_tokens[from] is { Kind: Kind.Word, Text: "case" or "if" or "begin" } && _match[from] == to - 1)
        {
            var bodies = BranchBodies(from).ToList();
            return bodies.Count > 0 && bodies.All(body => AddTails(body.Start, body.End, sites));
        }

        if (_tokens[from] is { Kind: Kind.Word, Text: "receive" or "try" or "maybe" } || _tokens[from].Line != _tokens[to - 1].Line) return false;
        sites.Add(new TailSite(from, to));
        return true;
    }

    /// <summary>The bodies of a case's or an if's clauses, or a begin's one.</summary>
    private IEnumerable<(int Start, int End)> BranchBodies(int opener)
    {
        var close = _match[opener];
        var level = _depth[opener] + 1;
        int from;

        switch (_tokens[opener].Text)
        {
            case "case":
                from = Find(opener + 1, close, "of", level);
                if (from < 0) yield break;
                from++;
                break;
            case "if":
                from = opener + 1;
                break;
            case "begin":
                yield return (opener + 1, close);
                yield break;
            default:
                yield break;
        }

        foreach (var body in ClauseBodies(from, close, level)) yield return body;
    }

    /// <summary>The expressions between two tokens, split at the commas at the first one's depth.</summary>
    private List<(int Start, int End)> Expressions(int start, int end) => start < end ? Split(start, end, ",", _depth[start]) : [];

    private List<(int Start, int End)> Split(int start, int end, string separator, int level)
    {
        var parts = new List<(int, int)>();
        var from = start;

        for (var index = start; index < end; index++)
        {
            if (_depth[index] != level || _tokens[index].Text != separator || _tokens[index].Kind is not (Kind.Symbol or Kind.Word)) continue;
            if (index > from) parts.Add((from, index));
            from = index + 1;
        }

        if (end > from) parts.Add((from, end));
        return parts;
    }

    private int Find(int start, int end, string text, int level)
    {
        for (var index = start; index < end; index++)
            if (_depth[index] == level && _tokens[index].Text == text && _tokens[index].Kind is Kind.Symbol or Kind.Word) return index;
        return -1;
    }

    /// <summary>How deep each token is, which closes each one that opens, and which are inside a fun - each form on its own.</summary>
    private void Nest()
    {
        var open = new Stack<int>();
        var funs = 0;

        for (var index = 0; index < _tokens.Count; index++)
        {
            var token = _tokens[index];
            if (token.Kind == Kind.EndDot)
            {
                open.Clear();
                funs = 0;
                continue;
            }

            _inFun[index] = funs > 0;
            if (Closes(token) && open.Count > 0)
            {
                var opener = open.Pop();
                _match[opener] = index;
                if (_tokens[opener].Text == "fun") funs--;
                _depth[index] = open.Count;
                continue;
            }

            _depth[index] = open.Count;
            if (!Opens(index)) continue;
            open.Push(index);
            if (token.Text == "fun") funs++;
        }
    }

    private static bool Closes(Token token) =>
        token is { Kind: Kind.Symbol, Text: ")" or "]" or "}" or ">>" } or { Kind: Kind.Word, Text: "end" };

    private bool Opens(int index)
    {
        var token = _tokens[index];
        if (token is { Kind: Kind.Symbol, Text: "(" or "[" or "{" or "<<" } or { Kind: Kind.Word, Text: "case" or "if" or "receive" or "begin" or "try" or "maybe" }) return true;
        if (token is not { Kind: Kind.Word, Text: "fun" }) return false;

        // fun(X) -> ... end and fun Name(X) -> ... end open a block; fun name/1 and fun module:name/1 do not.
        return index + 1 < _tokens.Count && (_tokens[index + 1].Text == "(" ||
                                             _tokens[index + 1].Kind == Kind.Variable && index + 2 < _tokens.Count && _tokens[index + 2].Text == "(");
    }

    /// <summary>Each function's clauses: a form that starts with a name and (, split at the ; between its clauses.</summary>
    private List<Clause> ClausesOf()
    {
        var clauses = new List<Clause>();
        var formStart = 0;

        for (var index = 0; index <= _tokens.Count; index++)
        {
            if (index < _tokens.Count && _tokens[index].Kind != Kind.EndDot) continue;
            if (index - formStart >= 4 && _tokens[formStart].Kind == Kind.Word && _tokens[formStart + 1].Text == "(")
            {
                var read = FunctionClauses(formStart, index).Select(part => ClauseOf(part.Start, part.End)).ToList();
                if (read.All(clause => clause is not null && clause.Name == _tokens[formStart].Text)) clauses.AddRange(read.OfType<Clause>());
            }

            formStart = index + 1;
        }

        return clauses;
    }

    /// <summary>A function's clauses, parted by the ; after each one's body: one before its -&gt; is between two parts of its guard.</summary>
    private List<(int Start, int End)> FunctionClauses(int start, int end)
    {
        var clauses = new List<(int, int)>();
        var from = start;

        foreach (var (partStart, partEnd) in Split(start, end, ";", 0))
        {
            if (Find(partStart, partEnd, "->", 0) < 0 && partEnd < end) continue;
            clauses.Add((from, partEnd));
            from = partEnd + 1;
        }

        return clauses;
    }

    private Clause? ClauseOf(int start, int end)
    {
        if (end - start < 4 || _tokens[start].Kind != Kind.Word || _tokens[start + 1].Text != "(" || _match[start + 1] < 0 || _match[start + 1] >= end) return null;
        var close = _match[start + 1];
        if (Find(close + 1, end, "->", 0) is not (var arrow and >= 0)) return null;

        var parameters = close == start + 2 ? [] : Split(start + 2, close, ",", 1);
        return new Clause(_tokens[start].Text, parameters.Count, start, arrow, end, parameters);
    }

    private static List<Token> Tokenize(IReadOnlyList<string> masked)
    {
        var tokens = new List<Token>();

        for (var index = 0; index < masked.Count; index++)
        {
            var text = masked[index];
            var at = 0;

            while (at < text.Length)
            {
                var character = text[at];
                if (char.IsWhiteSpace(character))
                {
                    at++;
                    continue;
                }

                var start = at;
                Kind kind;
                if (character == '$')
                {
                    at = Math.Min(text.Length, at + (at + 1 < text.Length && text[at + 1] == '\\' ? 3 : 2));
                    kind = Kind.Number;
                }
                else if (character is '"' or '\'')
                {
                    at++;
                    kind = Kind.Quote;
                }
                else if (char.IsLetter(character) || character == '_')
                {
                    while (at < text.Length && (char.IsLetterOrDigit(text[at]) || text[at] is '_' or '@')) at++;
                    kind = char.IsUpper(character) || character == '_' ? Kind.Variable : Kind.Word;
                }
                else if (char.IsDigit(character))
                {
                    at = NumberEnd(text, at);
                    kind = Kind.Number;
                }
                else if (character == '.' && (at + 1 >= text.Length || char.IsWhiteSpace(text[at + 1])))
                {
                    at++;
                    kind = Kind.EndDot;
                }
                else
                {
                    at += LongSymbols.FirstOrDefault(symbol => string.CompareOrdinal(text, at, symbol, 0, symbol.Length) == 0)?.Length ?? 1;
                    kind = Kind.Symbol;
                }

                tokens.Add(new Token(kind, text[start..at], index + 1, start, at));
            }
        }

        return tokens;
    }

    private static int NumberEnd(string text, int at)
    {
        while (at < text.Length && (char.IsLetterOrDigit(text[at]) || text[at] is '_' or '#')) at++;
        if (at + 1 >= text.Length || text[at] != '.' || !char.IsDigit(text[at + 1])) return at;

        at++;
        while (at < text.Length && (char.IsLetterOrDigit(text[at]) || text[at] == '_' || text[at] is '-' or '+' && text[at - 1] is 'e' or 'E')) at++;
        return at;
    }
}
