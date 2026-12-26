using System.Text.RegularExpressions;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Parsing;

namespace FixFinder.Core.Analysis.Dynamic;

/// <summary>
/// The root cause of an Erlang program stopping on undefined - or on false, none or error, which Erlang/OTP's functions give
/// back when they find nothing: the variable that held it, the line that gave it that value - which is where it went wrong,
/// as an Erlang variable keeps the first value it is given - and, when one of the program's own functions gave it, the line
/// of that function that gave it back.
/// </summary>
/// <remarks>
/// Erlang names the value in what it says - "called as undefined + 100", "no match of right hand side value false", "bad
/// map: undefined" - but not which variable held it, and the compiler can swap an operator's two sides, so which one held it
/// is read from a copy of the program instead: the copy prints, for every variable the line uses, the value it was given
/// where it was given it, and the one variable that held the value Erlang named is the one. Erlang does not read lines by
/// their indentation, so each print is written into the line it is about - wrapped around a value, or after a comma - and the
/// functions that print are written after the program's last line, so no line moves. Seen so with Erlang/OTP 29.
/// </remarks>
public static partial class ErlangUndefinedOrigin
{
    private const string Marker = BraceMissingValue.Marker;
    private const string Between = BraceMissingValue.Between;

    /// <summary>The copy's function that prints what it is given, with the words saying where, and gives it back as it was.</summary>
    private const string Said = "'fixfinder said'";

    /// <summary>The copy's function that prints the function that began and what each of its parameters was given.</summary>
    private const string Called = "'fixfinder called'";

    /// <summary>The atoms Erlang/OTP's functions give back when they find nothing - each seen given so with Erlang/OTP 29.</summary>
    private static readonly string[] Nothings = ["undefined", "false", "none", "error"];

    /// <summary>
    /// The atom Erlang said it could not use - undefined, false, none or error - read from its words, and from what a built-in
    /// was called as; null when the error is none of those Erlang names a value in, or names no such atom, or two.
    /// </summary>
    /// <param name="reason">Erlang's name for the error: badarith, badmatch, badmap, badarg, function_clause or case_clause.</param>
    /// <param name="rawText">What Erlang wrote, its called as line with it.</param>
    public static string? NothingIn(string? reason, string? message, string? rawText)
    {
        if (reason is null || message is null) return null;

        var calledAs = CalledAs(rawText);
        IEnumerable<string> values = reason switch
        {
            "badmatch" => After(message, "no match of right hand side value "),
            "badmap" => After(message, "bad map: "),
            "case_clause" => After(message, "no case clause matching "),
            "badarg" => message.StartsWith("bad argument: ", StringComparison.Ordinal) ? After(message, "bad argument: ") : Given(calledAs),
            "badarith" => Given(calledAs),
            "function_clause" => message.StartsWith("no function clause matching ", StringComparison.Ordinal)
                ? Arguments(message["no function clause matching ".Length..])
                : [],
            _ => [],
        };

        var named = values.Select(value => value.Trim()).Where(value => Nothings.Contains(value)).Distinct().ToList();
        return named is [var nothing] ? nothing : null;
    }

    private static IEnumerable<string> After(string message, string start) =>
        message.StartsWith(start, StringComparison.Ordinal) ? [message[start.Length..]] : [];

    /// <summary>What Erlang says a built-in or an operator was called as: <c>undefined + 100</c>, <c>length(undefined)</c>.</summary>
    private static string? CalledAs(string? rawText) =>
        rawText?.Split('\n').Select(line => line.Trim()).FirstOrDefault(line => line.StartsWith("called as ", StringComparison.Ordinal))?["called as ".Length..];

    /// <summary>The values a call was given, or an operator's sides.</summary>
    private static IEnumerable<string> Given(string? calledAs)
    {
        if (calledAs is null) return [];
        if (CallShape().IsMatch(calledAs)) return Arguments(calledAs);

        var sides = SplitOutside(calledAs, ' ');
        return sides.Count switch
        {
            3 => [sides[0], sides[2]],
            2 => [sides[1]],
            _ => [],
        };
    }

    [GeneratedRegex(@"^'?[a-z][\w@]*'?(?::'?[a-z][\w@]*'?)?\(")]
    private static partial Regex CallShape();

    /// <summary>The arguments of a call as Erlang writes it, <c>lists:sum(undefined,0)</c>.</summary>
    private static IEnumerable<string> Arguments(string call)
    {
        var open = call.IndexOf('(');
        var close = call.LastIndexOf(')');
        return open < 0 || close < open ? [] : SplitOutside(call[(open + 1)..close], ',');
    }

    /// <summary>The text split at each <paramref name="separator"/> outside brackets, text and quoted atoms.</summary>
    private static List<string> SplitOutside(string text, char separator)
    {
        var parts = new List<string>();
        var depth = 0;
        var start = 0;
        char? quote = null;

        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];
            if (quote is { } open)
            {
                if (character == '\\') index++;
                else if (character == open) quote = null;
                continue;
            }

            if (character is '"' or '\'') quote = character;
            else if (character is '(' or '[' or '{' or '<') depth++;
            else if (character is ')' or ']' or '}' or '>') depth--;
            else if (character == separator && depth == 0)
            {
                if (index > start) parts.Add(text[start..index]);
                start = index + 1;
            }
        }

        if (start < text.Length) parts.Add(text[start..]);
        return parts;
    }

    /// <summary>
    /// Runs a copy of the program that prints where each value the line uses was given, and says where the value Erlang
    /// named came from - or null when the line does not show it, more than one of its values held it, the copy could not
    /// print every one of them, or the copy does not stop the same way.
    /// </summary>
    /// <param name="frameSymbol">The function the program stopped in, as Erlang names it - a fun's or a list comprehension's is not followed.</param>
    /// <param name="calledFrom">The line of the same file the function it stopped in was called from, when the trace says so.</param>
    public static async Task<BraceTraced?> TraceAsync(string program, string file, string? typed, ParsedError error, int crashLine, string? frameSymbol,
        int? calledFrom, CancellationToken cancellationToken)
    {
        if (error.ExceptionType is not { } reason || NothingIn(reason, error.Message, error.RawText) is not { } nothing) return null;
        if (frameSymbol is not null && (frameSymbol.Contains("-fun-", StringComparison.Ordinal) || frameSymbol.Contains("-lc$", StringComparison.Ordinal) ||
                                        frameSymbol.Contains("-lbc$", StringComparison.Ordinal) || frameSymbol.Contains("-mc$", StringComparison.Ordinal))) return null;
        if (SourceFile.Read(file) is not { } source) return null;

        var module = new Module(source.Lines, CodeText.MaskAll(source.Lines, Syntax.Erlang));
        var useLine = crashLine;

        // An own function no clause of which takes the value stops at its own first line; the value is the call's, a line up the trace.
        if (reason == "function_clause" && module.Name is { } own && error.Message!.StartsWith($"no function clause matching {own}:", StringComparison.Ordinal))
        {
            if (calledFrom is not { } caller) return null;
            useLine = caller;
        }

        if (module.ClauseAround(useLine) is not { } useClause || module.FirstTokenOn(useLine) is not { } firstOnLine) return null;
        var useToken = Math.Max(firstOnLine, useClause.Arrow + 1);
        if (useToken >= useClause.End || module.LineOf(useToken) != useLine) return null;
        if (module.CallsLibraryThatGivesNothing(useLine)) return null;

        var matches = module.MatchesIn(useClause);
        var refusing = useLine != crashLine ? module.ClauseAround(crashLine)?.Name : null;
        var lineCalls = module.OwnCallsOn(useLine, useClause).Where(call => call.Name != refusing).ToList();
        if (lineCalls.Count > 1) return null;

        List<string> candidates;
        string? pattern = null;
        if (reason == "badmatch")
        {
            // What was matched is the right side of the line's =: a variable alone, or one call of the program's own.
            if (matches.Where(match => module.LineOf(match.Start) == useLine).ToList() is not [var matched]) return null;
            pattern = module.Written(matched.Start, matched.EqualsSign);
            if (module.VariableAlone(matched.EqualsSign + 1, matched.End) is { } alone) candidates = [alone];
            else if (lineCalls is [var whole] && whole.Start == matched.EqualsSign + 1 && whole.End == matched.End) candidates = [];
            else return null;
            if (candidates.Count > 0) lineCalls = [];
        }
        else
        {
            candidates = module.VariablesOn(useLine, useClause, matches);
        }

        if (candidates.Count == 0 && lineCalls.Count == 0) return null;
        if (Doing(error, reason, module.Masked(useLine), module.Name, pattern) is not { } doing) return null;

        var copy = new Copy(source.Lines);
        var sets = new Dictionary<string, List<Set>>();
        var parameters = new List<string>();

        foreach (var candidate in candidates)
        {
            var first = module.FirstOccurrence(candidate, useClause, useToken);
            if (first < 0) return null;
            if (first < useClause.Arrow)
            {
                parameters.Add(candidate);
                continue;
            }

            var found = matches.Where(match => match.Start < useToken && module.HasVariable(match.Start, match.EqualsSign, candidate)).ToList();
            if (!found.Any(match => match.Start <= first && first < match.EqualsSign)) return null;

            var setsOfCandidate = new List<Set>();
            foreach (var match in found)
            {
                var simple = module.VariableAlone(match.Start, match.EqualsSign) == candidate;
                if (!simple && match.Comma < 0) return null;
                setsOfCandidate.Add(new Set(module.LineOf(match.Start), candidate, match, simple));
            }

            sets[candidate] = setsOfCandidate;
        }

        // Nothing the copy prints for this call of the function may come from a call of it that ends before the line runs.
        var stoppedIn = useClause.Name;
        var firstPrinted = parameters.Count > 0 ? module.LineOf(useClause.First) : sets.Count > 0 ? sets.Values.SelectMany(each => each).Min(set => set.Line) + 1 : useLine;
        if (module.OwnCallsBetween(useClause, firstPrinted, useLine).Any(called => module.Reaches(called, stoppedIn))) return null;

        if (parameters.Count > 0) copy.Insert(module.LineOf(useClause.Arrow), module.EndOf(useClause.Arrow), " " + CallPrint(module, useClause, parameters) + ",");
        foreach (var set in sets.Values.SelectMany(each => each))
        {
            var words = $"set {set.Line} {set.Variable}";
            if (set.Simple) copy.Wrap(module, set.Match.EqualsSign + 1, set.Match.End, words);
            else copy.Insert(module.LineOf(set.Match.Comma), module.EndOf(set.Match.Comma), $" {Said}(\"{words}\", {set.Variable}),");
        }

        // Each function whose value is followed: what a variable was given by a call of the program's own, and the line's own call.
        var givers = new Dictionary<string, (Function Function, IReadOnlyList<TailSite>? Sites)>();
        void Follow(string name, int arity)
        {
            if (givers.ContainsKey(name) || name == stoppedIn || module.FunctionNamed(name, arity) is not { } function) return;
            var sites = module.TailSites(function);
            foreach (var clause in function.Clauses)
                copy.Insert(module.LineOf(clause.Arrow), module.EndOf(clause.Arrow), " " + CallPrint(module, clause, []) + ",");
            foreach (var site in sites ?? []) copy.Wrap(module, site.Start, site.End, $"gave {name} {module.LineOf(site.Start)}");
            givers[name] = (function, sites);
        }

        foreach (var set in sets.Values.SelectMany(each => each).Where(set => set.Simple))
            if (module.OwnCallAlone(set.Match.EqualsSign + 1, set.Match.End) is (var calledName, var calledArity)) Follow(calledName, calledArity);
        if (lineCalls is [var lineCall]) Follow(lineCall.Name, lineCall.Arity);

        if (await FixRun.RunChangedAsync(source, copy.Lines, program, typed, cancellationToken) is not { } run) return null;
        if (run.Error is not { } stopped || stopped.LanguageId != "erlang" || stopped.ExceptionType != error.ExceptionType ||
            stopped.Message != error.Message || LocalFixContext.OwnFrame(stopped)?.Line != crashLine) return null;

        var events = run.Lines.Select(printed => printed.Text.TrimEnd('\r', '\n'))
            .Where(text => text.StartsWith(Marker + " ", StringComparison.Ordinal))
            .Select(text => text[(Marker.Length + 1)..])
            .ToList();

        var story = new Story(module, events, crashLine, useLine, doing, reason, nothing);
        var held = candidates.Where(candidate => story.ValueOf(candidate, stoppedIn, sets.GetValueOrDefault(candidate)) == nothing).ToList();
        var others = candidates.Except(held).ToList();
        (Function Function, IReadOnlyList<TailSite>? Sites)? lineGiver = lineCalls is [var onLine] && givers.TryGetValue(onLine.Name, out var giving) ? giving : null;
        var lineGave = lineGiver is { } line ? story.LastGave(line.Function.Name, line.Sites) : null;

        RootCause? cause = null;
        if (held is [var name])
        {
            // The line's own call may have given the value too; it has to be seen giving something else.
            if (lineCalls.Count == 1 && (lineGave is null || lineGave == nothing)) return null;

            var lineGiverName = lineGiver?.Function.Name;
            if (parameters.Contains(name))
            {
                // Erlang keeps no frame for a tail call, so the line a function that calls itself was called from cannot be told.
                if (useLine != crashLine || calledFrom is not { } from || !module.CallsOn(from, stoppedIn) || module.CallsItself(stoppedIn)) return null;
                cause = story.FromParameter(name, useClause, from, others, lineGiverName);
            }
            else
            {
                (Function Function, IReadOnlyList<TailSite>? Sites)? giver = null;
                if (sets[name] is [{ Simple: true } only] && module.OwnCallAlone(only.Match.EqualsSign + 1, only.Match.End) is (var called, _) &&
                    givers.TryGetValue(called, out var given)) giver = given;
                cause = story.FromBinding(name, sets[name], useClause, giver, others, lineGiverName);
            }
        }
        else if (held.Count == 0 && lineGiver is { } giverOnLine && lineGave == nothing)
        {
            cause = story.FromCall(giverOnLine.Function, giverOnLine.Sites, useClause, candidates);
        }

        return cause is null ? null : new BraceTraced(cause, []);
    }

    /// <summary>
    /// What the line did with the value, with {0} where what held it goes - from what Erlang said and the line as written; null
    /// for an error not read here.
    /// </summary>
    private static string? Doing(ParsedError error, string reason, string useCode, string? module, string? pattern)
    {
        var operatorFrame = error.Frames.FirstOrDefault(frame => frame.RawLine?.TrimStart().StartsWith("in operator", StringComparison.Ordinal) == true);
        var operation = operatorFrame?.Symbol is { } symbol && symbol.LastIndexOf('/') is var slash and > 0 ? symbol[..slash] : null;

        switch (reason)
        {
            case "badarith":
                return operation is null ? null : $"uses {{0}} in arithmetic, with {operation}";
            case "badmatch":
                return pattern is null ? "matches {0} against a pattern" : $"matches {{0}} against {BraceMissingValue.Code(pattern)}";
            case "badmap":
                return "uses {0} as a map";
            case "case_clause":
                return "gives {0} to a case with no clause for it";
            case "badarg":
            {
                if (operation is not null) return $"uses {{0}} with {operation}";
                var function = error.Frames.FirstOrDefault()?.Symbol is { } called && called.LastIndexOf('/') is var end and > 0 ? called[..end] : null;
                return function is not null && Regex.IsMatch(useCode, $@"(?<![\w:@']){Regex.Escape(function)}\s*\(")
                    ? $"gives {{0}} to {function}"
                    : "gives {0} to a function that cannot take it";
            }
            case "function_clause":
            {
                var said = error.Message!["no function clause matching ".Length..];
                var called = said.IndexOf('(') is var open and > 0 ? said[..open] : said;
                if (module is not null && called.StartsWith(module + ":", StringComparison.Ordinal))
                    return $"gives {{0}} to {BraceMissingValue.Code(called[(module.Length + 1)..])}, which has no clause that takes it";
                return Regex.IsMatch(useCode, $@"(?<![\w:@']){Regex.Escape(called)}\s*\(")
                    ? $"gives {{0}} to {called}, which has no clause that takes it"
                    : "gives {0} to a function with no clause that takes it";
            }
            default:
                return null;
        }
    }

    /// <summary>The copy's call that prints the function beginning, with each of <paramref name="names"/> and each parameter that is a variable alone.</summary>
    private static string CallPrint(Module module, Clause clause, IEnumerable<string> names)
    {
        var shown = clause.Parameters.Select(parameter => module.VariableAlone(parameter.Start, parameter.End)).OfType<string>()
            .Concat(names).Where(name => !name.StartsWith('_')).Distinct()
            .Select(name => $"{{\"{name}\", {name}}}");
        return $"{Called}(\"call {clause.Name}\", [{string.Join(", ", shown)}])";
    }

    /// <summary>The two functions the copy is given, written after its last line.</summary>
    private static IReadOnlyList<string> Printers =>
    [
        $"{Said}(Words, Value) -> io:format(standard_error, \"{Marker} ~ts ~0tP~n\", [Words, Value, 12]), Value.",
        $"{Called}(Words, Given) -> io:format(standard_error, \"{Marker} ~ts~ts~n\", [Words, [io_lib:format(\"{Between}~ts = ~0tP\", [Name, Value, 12]) || {{Name, Value}} <- Given]]).",
    ];

    /// <summary>An = of a body: its first token, the =, where it ends, and the comma after it - or -1 when it is the last of its body.</summary>
    private sealed record MatchExpression(int Start, int EqualsSign, int End, int Comma);

    /// <summary>An = giving <paramref name="Variable"/> its value, on <paramref name="Line"/>: the variable alone, whose value is the right side's, or in a pattern.</summary>
    private sealed record Set(int Line, string Variable, MatchExpression Match, bool Simple);

    /// <param name="First">The token of its name.</param>
    /// <param name="Arrow">The token of the -> its body starts after.</param>
    /// <param name="End">The token after its body: the ; or the . that ends it.</param>
    private sealed record Clause(string Name, int Arity, int First, int Arrow, int End, IReadOnlyList<(int Start, int End)> Parameters);

    private sealed record Function(string Name, int Arity, IReadOnlyList<Clause> Clauses);

    /// <summary>A value a function gives back, its tokens from <paramref name="Start"/> to before <paramref name="End"/>, on one line.</summary>
    private sealed record TailSite(int Start, int End);

    /// <summary>A call of the program's own function: its name token, the token after its ), its name and how many arguments.</summary>
    private sealed record OwnCall(int Start, int End, string Name, int Arity);

    private enum Kind { Variable, Word, Number, Symbol, Quote, EndDot }

    private sealed record Token(Kind Kind, string Text, int Line, int Start, int End);

    /// <summary>The program's lines, read into tokens - text, quoted atoms and comments blanked first - and its functions' clauses.</summary>
    private sealed partial class Module
    {
        private static readonly string[] LongSymbols = ["=:=", "=/=", "...", "->", "<-", "<=", "=>", ":=", "==", "/=", "=<", ">=", "++", "--", "||", "<<", ">>", "::", "?="];

        private readonly IReadOnlyList<string> _lines;
        private readonly IReadOnlyList<string> _masked;
        private readonly List<Token> _tokens;
        private readonly int[] _depth;
        private readonly int[] _match;
        private readonly bool[] _inFun;

        public Module(IReadOnlyList<string> lines, IReadOnlyList<string> masked)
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

            foreach (var (branchStart, branchEnd) in Split(from, close, ";", level))
                if (Find(branchStart, branchEnd, "->", level) is var arrow and >= 0) yield return (arrow + 1, branchEnd);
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
                    var read = Split(formStart, index, ";", 0).Select(part => ClauseOf(part.Start, part.End)).ToList();
                    if (read.All(clause => clause is not null && clause.Name == _tokens[formStart].Text)) clauses.AddRange(read.OfType<Clause>());
                }

                formStart = index + 1;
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

    /// <summary>The copy's lines: the program's, with the prints written into them, and the functions that print after its last.</summary>
    private sealed class Copy(IReadOnlyList<string> original)
    {
        private readonly List<(int Line, int Column, int Order, string Text)> _inserted = [];

        public IReadOnlyList<string> Lines
        {
            get
            {
                var lines = original.ToArray();
                foreach (var (line, column, _, text) in _inserted.OrderByDescending(each => each.Column).ThenBy(each => each.Order))
                    lines[line - 1] = lines[line - 1].Insert(Math.Min(column, lines[line - 1].Length), text);
                return [.. lines, .. Printers];
            }
        }

        public void Insert(int line, int column, string text, int order = 0) => _inserted.Add((line, column, order, text));

        /// <summary>The value from token <paramref name="start"/> to before <paramref name="end"/> given to the copy's print, which gives it back as it was.</summary>
        public void Wrap(Module module, int start, int end, string words)
        {
            Insert(module.LineOf(start), module.StartOf(start), $"{Said}(\"{words}\", ");
            Insert(module.LineOf(end - 1), module.EndOf(end - 1), ")", 1);
        }
    }

    /// <summary>What the copy printed, read into what happened, in the program's own terms.</summary>
    private sealed class Story(Module module, List<string> events, int crashLine, int useLine, string doing, string reason, string nothing)
    {
        private string CopyStopped =>
            $"A copy of the program, printing where each value line {useLine} uses was given, stopped on line {crashLine} with the same {reason}.";

        private static string Code(string text) => BraceMissingValue.Code(text);

        private string Did(string what) => doing.Replace("{0}", what, StringComparison.Ordinal);

        private string Handle(string name) =>
            $"handle {nothing} in {Code(name)} - a case with a clause for {nothing} - before line {useLine} uses it";

        private string Stopped(string name, string stoppedIn) => useLine == crashLine
            ? $"The program stopped on line {crashLine}: it {Did(Code(name))}, and {Code(name)} is {nothing} there."
            : $"The program stopped on line {crashLine}, in {Code(stoppedIn)}: line {useLine} {Did(Code(name))}, and {Code(name)} is {nothing} there.";

        private static string[] Words(string said, int count) => said.Split(' ', count);

        /// <summary>Whether the copy printed this as the function beginning - not one whose name only starts the same.</summary>
        private static bool IsCallOf(string said, string function) =>
            said == $"call {function}" || said.StartsWith($"call {function}{Between}", StringComparison.Ordinal);

        /// <summary>The value the copy printed for the variable: its last = before the line, or what the function was called with.</summary>
        public string? ValueOf(string variable, string function, List<Set>? sets)
        {
            if (sets is null)
            {
                var call = events.LastOrDefault(said => IsCallOf(said, function));
                return call?.Split(Between).Skip(1).FirstOrDefault(part => part.StartsWith($"{variable} = ", StringComparison.Ordinal))?[(variable.Length + 3)..];
            }

            var lines = sets.Select(set => set.Line.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToHashSet();
            var set = events.LastOrDefault(said => Words(said, 4) is ["set", var line, var name, _] && lines.Contains(line) && name == variable);
            return set is null ? null : Words(set, 4)[3];
        }

        /// <summary>What the function last gave back, when every value it gives back was marked.</summary>
        public string? LastGave(string function, IReadOnlyList<TailSite>? sites)
        {
            if (sites is null) return null;
            var gave = events.LastOrDefault(said => said.StartsWith($"gave {function} ", StringComparison.Ordinal));
            return gave is null ? null : Words(gave, 4) is ["gave", _, _, var value] ? value : null;
        }

        private List<string> Evidence(string name, IReadOnlyList<string> others, string? lineGiver)
        {
            var evidence = new List<string>
            {
                CopyStopped,
                others.Count == 0
                    ? $"{Code(name)} was {nothing} when line {useLine} ran."
                    : $"{Code(name)} was {nothing} when line {useLine} ran, and {string.Join(" and ", others.Select(Code))} {(others.Count == 1 ? "was" : "were")} not.",
            };
            if (lineGiver is not null) evidence.Add($"{Code(lineGiver)}, called on line {useLine}, did not give back {nothing}.");
            return evidence;
        }

        /// <param name="subject">What held the value, as the sentence says it: a name as code, or what a function gave back.</param>
        private List<PathStep> Ending(string subject, Clause useClause)
        {
            if (useLine == crashLine) return [new PathStep(0, useClause.Name, crashLine, $"stops: it {Did(subject)}")];

            var stoppedIn = module.ClauseAround(crashLine)?.Name ?? useClause.Name;
            return
            [
                new PathStep(0, useClause.Name, useLine, Did(subject)),
                new PathStep(1, stoppedIn, crashLine, $"stops: no clause of {Code(stoppedIn)} takes {nothing}"),
            ];
        }

        public RootCause? FromBinding(string name, List<Set> sets, Clause useClause, (Function Function, IReadOnlyList<TailSite>? Sites)? giver,
            IReadOnlyList<string> others, string? lineGiver)
        {
            var lines = sets.Select(set => set.Line.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToHashSet();
            var lastSet = events.Select((said, index) => (Said: Words(said, 4), Index: index))
                .LastOrDefault(each => each.Said is ["set", var line, var variable, _] && lines.Contains(line) && variable == name);
            if (lastSet.Said is not ["set", var setLine, _, var held] || held != nothing || !int.TryParse(setLine, out var made)) return null;

            var set = sets.First(each => each.Line == made);
            var steps = new List<string> { Stopped(name, module.ClauseAround(crashLine)?.Name ?? useClause.Name) };
            var evidence = Evidence(name, others, lineGiver);
            var involved = new List<int> { made };
            var path = new List<PathStep>();
            var inFunction = useClause.Name;
            var whatToDo = $"Decide what the program should do when {Code(name)} is {nothing}, and {Handle(name)}.";

            evidence.Add(sets.Count == 1
                ? $"Line {made} gave {Code(name)} its value - an Erlang variable keeps the first value it is given - and it gave it {nothing}."
                : $"Line {made} gave {Code(name)} its value, of the {sets.Count} lines that can, and it gave it {nothing}.");

            var right = module.Written(set.Match.EqualsSign + 1, set.Match.End);
            if (set.Simple && right == nothing)
            {
                steps.Add($"{Code(name)} was given {nothing} on line {made}, {Code(module.Text(made))}, itself.");
                path.Add(new PathStep(0, inFunction, made, $"gives {Code(name)} {nothing}"));
                whatToDo = $"Give {Code(name)} a value line {useLine} can use on line {made}, or {Handle(name)}.";
            }
            else
            {
                steps.Add($"{Code(name)} was given {nothing} on line {made}: {Code(module.Text(made))}.");

                if (giver is { } giving && Gave(giving.Function, giving.Sites, events.Take(lastSet.Index).ToList(), steps, evidence, involved, path, made, inFunction) is { } said)
                {
                    whatToDo = $"{said} Or {Handle(name)}.";
                }
                else if (set.Simple && Library(set.Match.EqualsSign + 1, set.Match.End) is var (documented, toDo))
                {
                    steps.Add(documented);
                    whatToDo = $"{toDo}, and {Handle(name)}.";
                }

                path.Add(new PathStep(0, inFunction, made, $"gives {Code(name)} {nothing}"));
            }

            path.AddRange(Ending(Code(name), useClause));
            return Cause(name, made, steps, evidence, involved, whatToDo, path);
        }

        public RootCause? FromParameter(string name, Clause useClause, int calledFrom, IReadOnlyList<string> others, string? lineGiver)
        {
            var caller = module.ClauseAround(calledFrom)?.Name ?? "main";
            var steps = new List<string>
            {
                Stopped(name, module.ClauseAround(crashLine)?.Name ?? useClause.Name),
                $"{Code(name)} is a parameter of {Code(useClause.Name)}, and the call on line {calledFrom}, {Code(module.Text(calledFrom))}, gave it {nothing}.",
            };
            var evidence = Evidence(name, others, lineGiver);
            evidence.Add($"{Code(name)} was {nothing} when {Code(useClause.Name)} began, called from line {calledFrom}.");

            var path = new List<PathStep> { new(0, caller, calledFrom, $"calls {Code(useClause.Name)}, giving {Code(name)} {nothing}") };
            path.AddRange(Ending(Code(name), useClause).Select(step => step with { Depth = step.Depth + 1 }));

            return Cause(name, calledFrom, steps, evidence, [calledFrom],
                $"Make the call on line {calledFrom} give {Code(useClause.Name)} a value for {Code(name)} other than {nothing}, or {Handle(name)}.", path);
        }

        public RootCause? FromCall(Function giver, IReadOnlyList<TailSite>? sites, Clause useClause, IReadOnlyList<string> candidates)
        {
            var what = $"what {Code(giver.Name)} gave back";
            var steps = new List<string>
            {
                useLine == crashLine
                    ? $"The program stopped on line {crashLine}: it {Did(what)}, and {Code(giver.Name)} gave back {nothing}."
                    : $"The program stopped on line {crashLine}: line {useLine} {Did(what)}, and {Code(giver.Name)} gave back {nothing}.",
            };
            var evidence = new List<string> { CopyStopped };
            if (candidates.Count > 0)
                evidence.Add($"{string.Join(" and ", candidates.Select(Code))} {(candidates.Count == 1 ? "was" : "were")} not {nothing} when line {useLine} ran.");

            var involved = new List<int>();
            var path = new List<PathStep>();
            if (Gave(giver, sites, events, steps, evidence, involved, path, useLine, useClause.Name) is not { } said) return null;

            path.AddRange(Ending(what, useClause));
            var whatToDo = $"{said} Or keep what it gives back in a variable, and handle {nothing} in it - a case with a clause for {nothing} - " +
                           $"before line {useLine} uses it.";
            return Cause(giver.Name, involved[0], steps, evidence, involved, whatToDo, path);
        }

        /// <summary>
        /// Which line of the function gave back the value, from the last value it gave back before the events end - followed
        /// through each of its calls of itself whose value it gave back as it was. What to do, or null when the copy did not mark
        /// every value the function gives back, or the last it gave back was not the value.
        /// </summary>
        private string? Gave(Function giver, IReadOnlyList<TailSite>? sites, List<string> before, List<string> steps, List<string> evidence,
            List<int> involved, List<PathStep> path, int calledOn, string callerName)
        {
            if (sites is null) return null;

            var gaveIndex = before.FindLastIndex(said => said.StartsWith($"gave {giver.Name} ", StringComparison.Ordinal));
            if (gaveIndex < 0 || Words(before[gaveIndex], 4) is not ["gave", _, var gaveLine, var held] || held != nothing || !int.TryParse(gaveLine, out var returned)) return null;

            path.Add(new PathStep(0, callerName, calledOn, $"calls {Code(giver.Name)}"));

            // A value given back from a call of the function itself was given back by that call first, just before.
            var through = new List<int>();
            while (module.CallsOn(returned, giver.Name) && gaveIndex > 0 &&
                   before.FindLastIndex(gaveIndex - 1, said => said.StartsWith($"gave {giver.Name} ", StringComparison.Ordinal)) is var inner and >= 0 &&
                   Words(before[inner], 4) is ["gave", _, var innerLine, var innerHeld] && innerHeld == nothing && int.TryParse(innerLine, out var innerReturned))
            {
                through.Add(returned);
                (returned, gaveIndex) = (innerReturned, inner);
            }

            involved.Add(returned);
            var call = before.Take(gaveIndex).LastOrDefault(said => IsCallOf(said, giver.Name));
            var given = call?.Split(Between).Skip(1).ToList() ?? [];

            steps.Add($"{Code(giver.Name)} gave back {nothing} on line {returned}: {Code(module.Text(returned))}.");
            if (through.Count > 0)
                steps.Add($"Its calls of itself gave that {nothing} back as it was, on line {string.Join(" and line ", through.Distinct())}.");
            if (sites.FirstOrDefault(site => module.LineOf(site.Start) == returned) is { } site && Library(site.Start, site.End) is var (documented, _)) steps.Add(documented);
            if (given.Count > 0) steps.Add($"It was called with {string.Join(" and ", given)}.");

            evidence.Add($"{Code(giver.Name)}, called on line {calledOn}, gave back {nothing} from line {returned}.");
            path.Add(new PathStep(1, giver.Name, returned, $"gives back {nothing}"));

            return $"Decide what {Code(giver.Name)} should give back on line {returned}, and whether its callers expect {nothing}.";
        }

        /// <summary>
        /// What Erlang/OTP's documentation says of the library call that gives the value, when it is one that gives this atom for
        /// nothing found - and what to decide; null for any other. Each was seen giving it so with Erlang/OTP 29.
        /// </summary>
        private (string Said, string WhatToDo)? Library(int start, int end)
        {
            if (module.CallAlone(start, end) is not var (function, arguments)) return null;

            (string Atom, string Said, string WhatToDo)? known = (function, arguments.Count) switch
            {
                ("proplists:get_value", 2) =>
                    ("undefined", "proplists:get_value gives back undefined for a key the list does not have.", "Decide what the program should do for a key the list does not have"),
                ("proplists:lookup", 2) => ("none", "proplists:lookup gives back none for a key the list does not have.", "Decide what the program should do for a key the list does not have"),
                ("lists:keyfind", 3) => ("false", "lists:keyfind gives back false when no tuple in the list has the key at the position it is given.",
                    "Decide what the program should do when no tuple has that key"),
                ("lists:keysearch", 3) => ("false", "lists:keysearch gives back false when no tuple in the list has the key at the position it is given.",
                    "Decide what the program should do when no tuple has that key"),
                ("lists:search", 2) => ("false", "lists:search gives back false when no item passes its test.", "Decide what the program should do when no item passes the test"),
                ("maps:find", 2) => ("error", "maps:find gives back error for a key the map does not have.", "Decide what the program should do for a key the map does not have"),
                ("maps:get", 3) when arguments[2] == nothing =>
                    (nothing, $"maps:get gives back its third argument, {nothing}, for a key the map does not have.", "Decide what the program should do for a key the map does not have"),
                ("dict:find", 2) => ("error", "dict:find gives back error for a key the dictionary does not have.", "Decide what the program should do for a key the dictionary does not have"),
                ("orddict:find", 2) => ("error", "orddict:find gives back error for a key the dictionary does not have.", "Decide what the program should do for a key the dictionary does not have"),
                ("gb_trees:lookup", 2) => ("none", "gb_trees:lookup gives back none for a key the tree does not have.", "Decide what the program should do for a key the tree does not have"),
                ("application:get_env", 2) => ("undefined", "application:get_env gives back undefined for a setting the application does not have.",
                    "Decide what the program should do for a setting that is not there"),
                ("get" or "erlang:get", 1) => ("undefined", "get gives back undefined for a key the process dictionary does not have.",
                    "Decide what the program should do for a key the process dictionary does not have"),
                _ => null,
            };

            return known is { } library && library.Atom == nothing ? (library.Said, library.WhatToDo) : null;
        }

        private RootCause Cause(string name, int introduced, List<string> steps, List<string> evidence, List<int> involved, string whatToDo, List<PathStep> path) => new()
        {
            Name = name,
            Value = nothing,
            CrashLine = crashLine,
            IntroducedLine = introduced,
            IntroducedCode = module.Text(introduced),
            Steps = steps,
            Evidence = evidence,
            LinesInvolved = involved,
            WhatToDo = whatToDo,
            Path = path.Count > 1 ? path : [],
        };
    }

}
