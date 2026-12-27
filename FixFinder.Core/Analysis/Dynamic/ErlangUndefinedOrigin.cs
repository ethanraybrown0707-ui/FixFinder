using System.Text.RegularExpressions;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Parsing;
using static FixFinder.Core.Analysis.Dynamic.ErlangModule;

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

        var module = new ErlangModule(source.Lines, CodeText.MaskAll(source.Lines, Syntax.Erlang));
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
    private static string CallPrint(ErlangModule module, Clause clause, IEnumerable<string> names)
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

    /// <summary>An = giving <paramref name="Variable"/> its value, on <paramref name="Line"/>: the variable alone, whose value is the right side's, or in a pattern.</summary>
    private sealed record Set(int Line, string Variable, MatchExpression Match, bool Simple);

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
        public void Wrap(ErlangModule module, int start, int end, string words)
        {
            Insert(module.LineOf(start), module.StartOf(start), $"{Said}(\"{words}\", ");
            Insert(module.LineOf(end - 1), module.EndOf(end - 1), ")", 1);
        }
    }

    /// <summary>What the copy printed, read into what happened, in the program's own terms.</summary>
    private sealed class Story(ErlangModule module, List<string> events, int crashLine, int useLine, string doing, string reason, string nothing)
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
