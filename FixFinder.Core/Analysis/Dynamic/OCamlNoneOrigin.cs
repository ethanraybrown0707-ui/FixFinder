using System.Text.RegularExpressions;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Parsing;

namespace FixFinder.Core.Analysis.Dynamic;

/// <summary>
/// The root cause of an OCaml program stopping on None given to Option.get: the name that held it, the let that gave it None -
/// which is where it went wrong, as an OCaml name keeps the one value its let gives it - and, when one of the program's own
/// functions gave it, the line of that function that gave None back.
/// </summary>
/// <remarks>
/// Option.get given None raises Invalid_argument "option is None". OCaml does not read blocks by their indentation, so each
/// print the copy makes is wrapped around the value it is about, on that value's own line - no line moves. OCaml has no one
/// way to print any value, so the copy prints only whether each was None. Which let a name is in scope from cannot be told
/// from indentation either, so a name given a value in more than one place it could be seen from - a let above it in the
/// definition it stopped in, a parameter, a fun or a match's pattern there, or a let of the whole program above that
/// definition - is not followed.
/// </remarks>
public static partial class OCamlNoneOrigin
{
    /// <summary>What OCaml's Option.get raises Invalid_argument with when it is given None.</summary>
    public const string OptionGetMessage = "option is None";

    private const string Marker = BraceMissingValue.Marker;
    private const string Between = BraceMissingValue.Between;

    /// <summary>The name the copy keeps a value in while it prints whether it was None.</summary>
    private const string GivenBack = "fixfinder_gave";

    /// <summary>A lower-case name not after a . - not a module's or a field's.</summary>
    private const string Name = @"(?<![\w.'])(?<name>[a-z_][\w']*)";

    /// <summary>
    /// What held None - a name, or one of the program's functions whose result Option.get was given straight away - and what
    /// the line did with it, with {0} where what held it goes. Null when the error is not Option.get given None, or the line
    /// calls Option.get more than once, so which time cannot be told.
    /// </summary>
    public static (string Doing, string? Name, string? CalledFunction)? Read(string? exceptionType, string? message, string line)
    {
        if (exceptionType != "Invalid_argument" || message != OptionGetMessage) return null;

        var masked = CodeText.Mask(line, Syntax.OCaml);
        if (OptionGet().Matches(masked).Count != 1) return null;

        const string calls = "calls Option.get on {0}";
        if (OptionGetOnName().Match(masked) is { Success: true } given) return (calls, given.Groups["name"].Value, null);
        if (PipedToOptionGet().Match(masked) is { Success: true } piped) return (calls, piped.Groups["name"].Value, null);
        if (OptionGetOnCall().Match(masked) is { Success: true } called) return (calls, null, called.Groups["name"].Value);
        return null;
    }

    [GeneratedRegex(@"\bOption\.get\b")]
    private static partial Regex OptionGet();

    [GeneratedRegex(@"\bOption\.get\s+" + Name + @"(?![\w'.(\[])")]
    private static partial Regex OptionGetOnName();

    [GeneratedRegex(Name + @"\s*\|>\s*Option\.get\b")]
    private static partial Regex PipedToOptionGet();

    [GeneratedRegex(@"\bOption\.get\s*\(\s*" + Name + @"\s+[^()]*(?:\([^()]*\)[^()]*)*\)")]
    private static partial Regex OptionGetOnCall();

    /// <summary>
    /// Runs a copy of the program with the places the None could have come from marked, and says where it came from - or null
    /// when the line does not show what held it, the name is given a value in more than one place, the place that gave it
    /// cannot be marked, or the copy does not stop the same way.
    /// </summary>
    /// <param name="calledFrom">The line of the same file the function it stopped in was called from, when the trace says so.</param>
    public static async Task<BraceTraced?> TraceAsync(string program, string file, string? typed, ParsedError error, int crashLine, int? calledFrom,
        CancellationToken cancellationToken)
    {
        if (SourceFile.Read(file) is not { } source || source.Line(crashLine) is not { } line) return null;
        if (Read(error.ExceptionType, error.Message, line) is not var (doing, name, calledFunction)) return null;

        var script = new Script(source.Lines, CodeText.MaskAll(source.Lines, Syntax.OCaml));
        if (script.DefinitionAround(crashLine) is not { } stoppedIn) return null;
        var copy = new Copy(source.Lines);
        Binding? binding = null;
        Definition? giver = null;
        IReadOnlyList<TailSite>? givenAt = null;
        var parameter = false;

        if (name is not null)
        {
            switch (script.PlacesGiving(name, stoppedIn, crashLine))
            {
                case [Place { Kind: PlaceKind.Let } only] when script.BindingAt(only) is { } found:
                    // A function that calls itself may give the name a value again in a call that ends before this one stops.
                    if (found.Line >= stoppedIn.Header && script.Recursive(stoppedIn)) return null;
                    binding = found;
                    copy.Wrap(found.Line, found.Start, found.End, SetPrint(found.Line));
                    giver = script.OwnFunctionGiving(found.Right);
                    break;
                case [Place { Kind: PlaceKind.Parameter } only] when only.Line == stoppedIn.Header && stoppedIn.Parameters.Contains(name):
                    // Not given a value in the function it stopped in: a parameter, given None by the call - which OCaml keeps no
                    // frame of when the call was the last thing its caller did, so not for a function that calls itself.
                    if (calledFrom is null || calledFrom >= stoppedIn.Header && calledFrom <= stoppedIn.End || script.Recursive(stoppedIn) ||
                        !script.CallsOn(calledFrom.Value, stoppedIn.Name) || script.BodyStartColumn(stoppedIn) is not { } column) return null;
                    copy.Insert(stoppedIn.BodyStart, column, $"{CallPrint(stoppedIn, name)}; ");
                    parameter = true;
                    break;
                default:
                    return null;
            }
        }
        else
        {
            giver = script.Definitions.SingleOrDefault(definition => definition.Name == calledFunction && (definition.Parameters.Count > 0 || definition.IsFunctionKeyword));
            if (giver is null) return null;
        }

        if (giver is not null && giver != stoppedIn)
        {
            givenAt = script.TailSites(giver);
            foreach (var site in givenAt ?? []) copy.Wrap(site.Line, site.Start, site.End, GavePrint(giver.Name, site.Line));
        }

        if (await FixRun.RunChangedAsync(source, copy.Lines, program, typed, cancellationToken) is not { } run) return null;
        if (run.Error is not { } stopped || stopped.LanguageId != "ocaml" || stopped.ExceptionType != error.ExceptionType ||
            stopped.Message != error.Message || LocalFixContext.OwnFrame(stopped)?.Line != crashLine) return null;

        var events = run.Lines.Select(printed => printed.Text.TrimEnd('\r', '\n'))
            .Where(text => text.StartsWith(Marker + " ", StringComparison.Ordinal))
            .Select(text => text[(Marker.Length + 1)..])
            .ToList();

        var story = new Story(script, events, crashLine, doing, error.ExceptionType ?? "Invalid_argument");
        var cause = name is null ? story.FromCall(giver!, givenAt)
            : parameter ? story.FromParameter(name, stoppedIn, calledFrom!.Value)
            : story.FromBinding(name, binding!, stoppedIn, giver == stoppedIn ? null : giver, givenAt);

        return cause is null ? null : new BraceTraced(cause, []);
    }

    /// <summary>OCaml that is "None" for None and "value" for Some - so it type-checks only for an option, which what Option.get is given is.</summary>
    private static string NoneOrValue(string expression) => $"(match {expression} with None -> \"None\" | Some _ -> \"value\")";

    private static string Print(string words, string expression) => $"prerr_endline (\"{Marker} {words}\" ^ {NoneOrValue(expression)})";

    private static string SetPrint(int line) => Print($"set {line} ", GivenBack);

    private static string GavePrint(string function, int line) => Print($"gave {function} {line} ", GivenBack);

    private static string CallPrint(Definition function, string parameter) => Print($"call {function.Name}{Between}{parameter} = ", parameter);

    private enum PlaceKind { Let, Parameter, Other }

    /// <summary>A place the line can see that gives the name a value: a let of it alone, a parameter of a function's let, or anything else - a fun, a pattern, a for, a let of several names.</summary>
    private sealed record Place(PlaceKind Kind, int Line, int Start, int End);

    /// <summary>A let giving the name a value on one line: its right side from <paramref name="Start"/> to <paramref name="End"/> of line <paramref name="Line"/>.</summary>
    private sealed record Binding(int Line, int Start, int End, string Right);

    /// <summary>A let at the start of a line - a function's, a value's, or the program's own let () = - from its line to the line before the next one.</summary>
    /// <param name="BodyStart">The line its body starts on: its own, when the body follows the =, or the next line with code.</param>
    private sealed record Definition(string Name, int Header, int BodyStart, int End, IReadOnlyList<string> Parameters, bool IsFunctionKeyword);

    /// <summary>A value the function gives back, from <paramref name="Start"/> to <paramref name="End"/> of line <paramref name="Line"/>.</summary>
    private sealed record TailSite(int Line, int Start, int End);

    /// <summary>The program's lines, as written and with their text and comments blanked.</summary>
    private sealed partial class Script(IReadOnlyList<string> lines, IReadOnlyList<string> masked)
    {
        public IReadOnlyList<Definition> Definitions { get; } = DefinitionsOf(masked);

        public string Text(int line) => line >= 1 && line <= lines.Count ? lines[line - 1].Trim() : "";

        private string Masked(int line) => line >= 1 && line <= masked.Count ? masked[line - 1] : "";

        public Definition? DefinitionAround(int line) => Definitions.LastOrDefault(definition => definition.Header <= line && line <= definition.End);

        public bool CallsOn(int line, string function) => Regex.IsMatch(Masked(line), $@"(?<![\w.']){Regex.Escape(function)}(?![\w'])");

        /// <summary>Whether the function names itself in its body - a call of itself.</summary>
        public bool Recursive(Definition definition)
        {
            if (!Regex.IsMatch(definition.Name, @"^[a-z_][\w']*$")) return false;
            var header = Masked(definition.Header);
            var afterEquals = HeaderOf().Match(header) is { Success: true } read ? read.Groups["after"].Value : "";
            var body = Enumerable.Range(definition.Header + 1, Math.Max(0, definition.End - definition.Header)).Select(Masked).Prepend(afterEquals);
            return body.Any(text => Regex.IsMatch(text, $@"(?<![\w.']){Regex.Escape(definition.Name)}(?![\w'])"));
        }

        /// <summary>The column the function's body starts at on its first line - after the = when it follows it - or null for a body that is a function keyword's cases.</summary>
        public int? BodyStartColumn(Definition definition)
        {
            if (definition.IsFunctionKeyword) return null;
            var text = Masked(definition.BodyStart);
            if (definition.BodyStart == definition.Header)
            {
                var equals = HeaderOf().Match(text) is { Success: true } read ? read.Groups["after"].Index : -1;
                if (equals < 0) return null;
                while (equals < text.Length && char.IsWhiteSpace(text[equals])) equals++;
                return equals;
            }

            var column = text.Length - text.TrimStart().Length;
            return column < text.Length ? column : null;
        }

        /// <summary>
        /// Every place the line could see the name from that gives it a value: in the definition it stopped in, above the line - and
        /// on it, before the Option.get - a let of it, a parameter of a let of a function, a fun's parameter, a match's or a
        /// function's pattern, a for's counter; and above that definition, a let of the whole program. A name given a value inside
        /// another definition cannot be seen from this one.
        /// </summary>
        public List<Place> PlacesGiving(string name, Definition stoppedIn, int line)
        {
            var places = new List<Place>();
            var word = new Regex($@"(?<![\w.']){Regex.Escape(name)}(?![\w'])");

            foreach (var above in Definitions.Where(definition => definition.Header < stoppedIn.Header))
            {
                if (HeaderOf().Match(Masked(above.Header)) is not { Success: true } header) continue;
                var words = WordsOf(header.Groups["head"].Value);
                if (header.Groups["head"].Value.TrimStart().StartsWith('(') ? word.IsMatch(header.Groups["head"].Value) : words.FirstOrDefault() == name)
                    places.Add(new Place(words.Count == 1 && words[0] == name ? PlaceKind.Let : PlaceKind.Other, above.Header, 0, header.Groups["after"].Index));
            }

            for (var number = stoppedIn.Header; number <= line && number <= masked.Count; number++)
            {
                var text = number == line && OptionGet().Match(Masked(number)) is { Success: true } use ? Masked(number)[..use.Index] : Masked(number);

                foreach (Match let in LetHead().Matches(text))
                {
                    var head = let.Groups["head"].Value;
                    var words = WordsOf(head);
                    if (!words.Contains(name)) continue;

                    if (head.TrimStart().StartsWith('(') || words.Count > 1 && words[0] == name) places.Add(new Place(PlaceKind.Other, number, let.Index, let.Index + let.Length));
                    else if (words.Count == 1) places.Add(new Place(PlaceKind.Let, number, let.Index, let.Index + let.Length));
                    else places.Add(new Place(PlaceKind.Parameter, number, let.Index, let.Index + let.Length));
                }

                foreach (Match fun in FunHead().Matches(text))
                    if (word.IsMatch(fun.Groups["parameters"].Value)) places.Add(new Place(PlaceKind.Other, number, fun.Index, fun.Index + fun.Length));

                foreach (Match pattern in PatternHead().Matches(text))
                    if (word.IsMatch(pattern.Groups["pattern"].Value)) places.Add(new Place(PlaceKind.Other, number, pattern.Index, pattern.Index + pattern.Length));

                if (Regex.IsMatch(text, $@"\bfor\s+{Regex.Escape(name)}\s*=")) places.Add(new Place(PlaceKind.Other, number, 0, 0));
            }

            return places;
        }

        /// <summary>The let's right side, when it is on the let's own line: ended by in, or the whole of a let at the start of a line that is all of its definition.</summary>
        public Binding? BindingAt(Place place)
        {
            var text = Masked(place.Line);
            var start = place.End;
            var code = text[start..].TrimEnd();
            int end;

            if (Regex.Match(code, @"\s+in$") is { Success: true } closing) end = start + closing.Index;
            else if (place.Start == 0 && DefinitionAround(place.Line) is { } definition && definition.Header == place.Line && definition.End == place.Line) end = start + code.Length;
            else return null;

            while (start < end && char.IsWhiteSpace(text[start])) start++;
            if (start >= end || !Balanced(text[start..end])) return null;
            return new Binding(place.Line, start, end, lines[place.Line - 1][start..end]);
        }

        /// <summary>The program's own function the right side calls last - alone, or as the last step of a pipeline.</summary>
        public Definition? OwnFunctionGiving(string right) =>
            Regex.Match(LastStep(CodeText.Mask(right, Syntax.OCaml)), @"^(?<name>[a-z_][\w']*)\b") is { Success: true } called
                ? Definitions.SingleOrDefault(definition => definition.Name == called.Groups["name"].Value && (definition.Parameters.Count > 0 || definition.IsFunctionKeyword))
                : null;

        public static string LastStep(string right) =>
            right.LastIndexOf("|>", StringComparison.Ordinal) is var pipe and >= 0 ? right[(pipe + 2)..].Trim() : right.Trim();

        /// <summary>
        /// Each place the function gives back a value from - each one-line case of the function keyword's, or of the match its
        /// body is, or its one line alone - or null when one of them runs over more than one line or goes on into another
        /// match, let or fun, so the copy could not mark every one.
        /// </summary>
        public IReadOnlyList<TailSite>? TailSites(Definition function)
        {
            var body = Enumerable.Range(function.BodyStart, function.End - function.BodyStart + 1).Where(number => Masked(number).Trim().Length > 0).ToList();
            if (body.Count == 0) return null;

            var arms = body;
            if (!function.IsFunctionKeyword)
            {
                var first = Masked(body[0]).Trim();
                if (body.Count == 1)
                {
                    var column = BodyStartColumn(function);
                    var text = Masked(body[0]);
                    if (column is not { } start || start >= text.TrimEnd().Length) return null;
                    var value = text[start..text.TrimEnd().Length];
                    return GoesOn(value) ? null : [new TailSite(body[0], start, text.TrimEnd().Length)];
                }

                if (!Regex.IsMatch(first, @"^match\b.*\bwith$")) return null;
                arms = body.Skip(1).ToList();
            }
            else if (function.BodyStart == function.Header)
            {
                arms = body.Skip(1).ToList();
            }

            var sites = new List<TailSite>();
            foreach (var number in arms)
            {
                var text = Masked(number);
                if (!text.TrimStart().StartsWith('|') || ArrowOutsideBrackets(text) is not { } arrow) return null;

                var start = arrow + 2;
                while (start < text.Length && char.IsWhiteSpace(text[start])) start++;
                var end = text.TrimEnd().Length;
                if (start >= end || GoesOn(text[start..end])) return null;
                sites.Add(new TailSite(number, start, end));
            }

            return sites.Count > 0 ? sites : null;
        }

        /// <summary>The value written on a site's line, as the program writes it.</summary>
        public string Value(TailSite site) => lines[site.Line - 1][site.Start..site.End];

        /// <summary>A value that runs on: unbalanced, or with a match, function, let, fun or try outside its brackets, which would take in what follows.</summary>
        private static bool GoesOn(string value)
        {
            if (!Balanced(value)) return true;

            var depth = 0;
            var outside = new System.Text.StringBuilder();
            foreach (var character in value)
            {
                if (character is '(' or '[' or '{') depth++;
                else if (character is ')' or ']' or '}') depth--;
                outside.Append(depth == 0 ? character : ' ');
            }

            return Regex.IsMatch(outside.ToString(), @"\b(?:match|function|let|fun|try)\b");
        }

        private static int? ArrowOutsideBrackets(string text)
        {
            var depth = 0;
            for (var index = 0; index + 1 < text.Length; index++)
            {
                if (text[index] is '(' or '[' or '{') depth++;
                else if (text[index] is ')' or ']' or '}') depth--;
                else if (depth == 0 && text[index] == '-' && text[index + 1] == '>') return index;
            }

            return null;
        }

        private static bool Balanced(string code)
        {
            var depth = 0;
            foreach (var character in code)
            {
                if (character is '(' or '[' or '{') depth++;
                else if (character is ')' or ']' or '}' && --depth < 0) return false;
            }

            return depth == 0;
        }

        /// <summary>The names in a let's or a fun's head, in order: <c>f (x : int) ~y ()</c> gives f, x, y.</summary>
        private static List<string> WordsOf(string head)
        {
            var words = new List<string>();
            var depth = 0;
            var typed = false;

            foreach (Match token in Regex.Matches(head, @"[a-z_][\w']*|[A-Z][\w']*|[()\[\]{}:]"))
            {
                switch (token.Value)
                {
                    case "(" or "[" or "{":
                        depth++;
                        break;
                    case ")" or "]" or "}":
                        depth--;
                        typed = false;
                        break;
                    case ":":
                        typed = true;
                        break;
                    default:
                        if (!typed && (char.IsLower(token.Value[0]) || token.Value[0] == '_') && token.Value is not ("rec" or "_")) words.Add(token.Value);
                        break;
                }

                if (depth == 0 && token.Value == ")") typed = false;
            }

            return words;
        }

        /// <summary>A let's or an and's head, up to its = - not a let open, let module or let exception, whose own words are not names it gives a value.</summary>
        [GeneratedRegex(@"(?<![\w.'])(?:let|and)\s+(?:rec\s+)?(?<head>(?:(?!\b(?:let|and|in|open|module|exception)\b)[^=])*?)\s*=(?![=>])")]
        private static partial Regex LetHead();

        [GeneratedRegex(@"\bfun\s+(?<parameters>.*?)->")]
        private static partial Regex FunHead();

        [GeneratedRegex(@"(?:\||\bwith\b|\bfunction\b)\s*(?<pattern>[^|]*?)(?:\bwhen\b[^|]*?)?->")]
        private static partial Regex PatternHead();

        [GeneratedRegex(@"^(?:let|and)\s+(?:rec\s+)?(?<head>[^=]*?)\s*=(?![=>])(?<after>.*)$")]
        private static partial Regex HeaderOf();

        /// <summary>Each let at the start of a line, to the last line with code before the next line that starts with code.</summary>
        private static List<Definition> DefinitionsOf(IReadOnlyList<string> masked)
        {
            var definitions = new List<Definition>();
            var starts = Enumerable.Range(0, masked.Count).Where(index => masked[index].Length > 0 && !char.IsWhiteSpace(masked[index][0])).ToList();

            for (var each = 0; each < starts.Count; each++)
            {
                var index = starts[each];
                if (HeaderOf().Match(masked[index]) is not { Success: true } header) continue;

                var last = (each + 1 < starts.Count ? starts[each + 1] : masked.Count) - 1;
                while (last > index && masked[last].Trim().Length == 0) last--;

                var words = WordsOf(header.Groups["head"].Value);
                var after = header.Groups["after"].Value.Trim();
                var name = header.Groups["head"].Value.Trim() == "()" ? "()" : words.FirstOrDefault() ?? "";
                var bodyStart = after.Length > 0 ? index + 1 : NextWithCode(masked, index + 1, last) + 1;

                definitions.Add(new Definition(name, index + 1, bodyStart, last + 1, words.Skip(1).ToList(), after == "function"));
            }

            return definitions;
        }

        private static int NextWithCode(IReadOnlyList<string> masked, int from, int last)
        {
            for (var index = from; index <= last; index++)
                if (masked[index].Trim().Length > 0) return index;
            return from;
        }
    }

    /// <summary>The copy's lines: the program's, with the prints written into them where they go.</summary>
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
                return lines;
            }
        }

        public void Insert(int line, int column, string text, int order = 0) => _inserted.Add((line, column, order, text));

        /// <summary>The value from <paramref name="start"/> to <paramref name="end"/> of the line kept while <paramref name="print"/> runs, then given as it was.</summary>
        public void Wrap(int line, int start, int end, string print)
        {
            Insert(line, start, $"(let {GivenBack} = (");
            Insert(line, end, $") in {print}; {GivenBack})", 1);
        }
    }

    /// <summary>What the copy printed, read into what happened, in the program's own terms.</summary>
    private sealed class Story(Script script, List<string> events, int crashLine, string doing, string errorName)
    {
        private const string None = "None";

        private string CopyStopped =>
            $"A copy of the program, printing a line wherever the None could come from, stopped on line {crashLine} with the same {errorName}.";

        private static string Code(string text) => BraceMissingValue.Code(text);

        private string Did(string what) => doing.Replace("{0}", what, StringComparison.Ordinal);

        private string Handle(string name) =>
            $"handle None in {Code(name)} - a match with a case for Some and one for None, or Option.value with a default - before line {crashLine} uses it";

        private static string FunctionName(Definition? definition) => definition is null || definition.Name == "()" ? "<module>" : definition.Name;

        public RootCause? FromBinding(string name, Binding binding, Definition? stoppedIn, Definition? giver, IReadOnlyList<TailSite>? givenAt)
        {
            var lastSet = events.Select((said, index) => (Said: said.Split(' '), Index: index)).LastOrDefault(each => each.Said is ["set", _, _]);
            if (lastSet.Said is not ["set", var setLine, var held] || held != None || !int.TryParse(setLine, out var made) || made != binding.Line) return null;

            var steps = new List<string> { $"The program stopped on line {crashLine}: it {Did(Code(name))}, but {Code(name)} is None there." };
            var evidence = new List<string>
            {
                CopyStopped,
                $"{Code(name)} was None when line {crashLine} ran.",
                $"Line {made} gave {Code(name)} its value - an OCaml name keeps the value its let gives it - and it gave it None.",
            };
            var involved = new List<int> { made };
            var path = new List<PathStep>();
            var inFunction = FunctionName(stoppedIn);
            var whatToDo = $"Decide what the program should do when {Code(name)} is None, and {Handle(name)}.";

            if (Regex.IsMatch(Script.LastStep(binding.Right), @"^None$"))
            {
                steps.Add($"{Code(name)} was given None on line {made}, {Code(script.Text(made))}, and nothing changed it after that.");
                path.Add(new PathStep(0, inFunction, made, $"gives {Code(name)} None"));
                whatToDo = $"Give {Code(name)} Some value on line {made}, or {Handle(name)}.";
            }
            else
            {
                steps.Add($"{Code(name)} was given None on line {made}: {Code(script.Text(made))}.");

                if (giver is not null && Gave(giver, givenAt, events.Take(lastSet.Index).ToList(), steps, evidence, involved, path, made, inFunction) is { } said)
                {
                    whatToDo = $"{said} Or {Handle(name)}.";
                }
                else if (Library(binding.Right) is var (documented, toDo))
                {
                    steps.Add(documented);
                    whatToDo = $"{toDo}, and {Handle(name)}.";
                }

                path.Add(new PathStep(0, inFunction, made, $"gives {Code(name)} None"));
            }

            path.Add(new PathStep(0, inFunction, crashLine, $"stops: it {Did(Code(name))}"));
            return Cause(name, made, steps, evidence, involved, whatToDo, path);
        }

        public RootCause? FromParameter(string name, Definition stoppedIn, int calledFrom)
        {
            var call = events.LastOrDefault(said => said.StartsWith($"call {stoppedIn.Name}{Between}", StringComparison.Ordinal));
            if (call is null || !call.Split(Between).Skip(1).Contains($"{name} = None")) return null;

            var caller = FunctionName(script.DefinitionAround(calledFrom));
            var steps = new List<string>
            {
                $"The program stopped on line {crashLine}: it {Did(Code(name))}, but {Code(name)} is None there.",
                $"{Code(name)} is a parameter of {Code(stoppedIn.Name)}, and the call on line {calledFrom}, {Code(script.Text(calledFrom))}, gave it None.",
            };
            var evidence = new List<string>
            {
                CopyStopped,
                $"{Code(name)} was None when {Code(stoppedIn.Name)} began, called from line {calledFrom}, and nothing above line {crashLine} gives it another value.",
            };
            var path = new List<PathStep>
            {
                new(0, caller, calledFrom, $"calls {Code(stoppedIn.Name)}, giving {Code(name)} None"),
                new(1, stoppedIn.Name, crashLine, $"stops: it {Did(Code(name))}"),
            };

            return Cause(name, calledFrom, steps, evidence, [calledFrom], $"Make the call on line {calledFrom} give {Code(stoppedIn.Name)} Some value for {Code(name)}, or {Handle(name)}.", path);
        }

        public RootCause? FromCall(Definition giver, IReadOnlyList<TailSite>? givenAt)
        {
            var steps = new List<string> { $"The program stopped on line {crashLine}: it {Did($"what {Code(giver.Name)} gave back")}, but {Code(giver.Name)} gave back None." };
            var evidence = new List<string> { CopyStopped };
            var involved = new List<int>();
            var path = new List<PathStep>();
            var inFunction = FunctionName(script.DefinitionAround(crashLine));
            if (Gave(giver, givenAt, events, steps, evidence, involved, path, crashLine, inFunction) is not { } said) return null;

            path.Add(new PathStep(0, inFunction, crashLine, $"stops: it {Did($"what {Code(giver.Name)} gave back")}"));
            var whatToDo = $"{said} Or keep what it gives back under a name, and handle None in it - a match with a case for Some and one for None, or " +
                           $"Option.value with a default - before line {crashLine} uses it.";
            return Cause(giver.Name, involved[0], steps, evidence, involved, whatToDo, path);
        }

        /// <summary>
        /// Which line of the function gave back the None, from the last value it gave back before the events end - followed through
        /// each of its calls of itself whose value it gave back as it was. What to do, or null when the copy did not mark every value
        /// the function gives back, or the last it gave back was not None.
        /// </summary>
        private string? Gave(Definition giver, IReadOnlyList<TailSite>? givenAt, List<string> before, List<string> steps, List<string> evidence,
            List<int> involved, List<PathStep> path, int calledOn, string callerName)
        {
            if (givenAt is null) return null;

            var gaveIndex = before.FindLastIndex(said => said.StartsWith($"gave {giver.Name} ", StringComparison.Ordinal));
            if (gaveIndex < 0 || before[gaveIndex].Split(' ') is not ["gave", _, var gaveLine, var held] || held != None || !int.TryParse(gaveLine, out var returned)) return null;

            path.Add(new PathStep(0, callerName, calledOn, $"calls {Code(giver.Name)}"));

            // A value given back from a call of the function itself was given back by that call first - printed just before, with
            // nothing printed between.
            var through = new List<int>();
            while (givenAt.FirstOrDefault(site => site.Line == returned) is { } site &&
                   Regex.IsMatch(script.Value(site), $@"(?<![\w.']){Regex.Escape(giver.Name)}(?![\w'])") && gaveIndex > 0 &&
                   before[gaveIndex - 1].Split(' ') is ["gave", var innerFunction, var innerLine, var innerHeld] && innerFunction == giver.Name &&
                   innerHeld == None && int.TryParse(innerLine, out var innerReturned))
            {
                through.Add(returned);
                (returned, gaveIndex) = (innerReturned, gaveIndex - 1);
            }

            involved.Add(returned);
            steps.Add($"{Code(giver.Name)} gave back None on line {returned}: {Code(script.Text(returned))}.");
            if (through.Count > 0)
                steps.Add($"Its calls of itself gave that None back as it was, on line {string.Join(" and line ", through.Distinct())}.");
            if (givenAt.FirstOrDefault(site => site.Line == returned) is { } given && Library(script.Value(given)) is var (documented, _)) steps.Add(documented);

            evidence.Add($"{Code(giver.Name)}, called on line {calledOn}, gave back None from line {returned}.");
            path.Add(new PathStep(1, giver.Name, returned, "gives back None"));

            return $"Decide what {Code(giver.Name)} should give back on line {returned}, and whether its callers expect None.";
        }

        /// <summary>
        /// What OCaml's documentation says of the library call that gives the value, when it is one that gives None - and what to
        /// decide; null for any other.
        /// </summary>
        private static (string Said, string WhatToDo)? Library(string right)
        {
            var lastStep = Script.LastStep(right);
            if (Regex.IsMatch(lastStep, @"^List\.find_opt\b"))
                return ("List.find_opt gives back None when no item passes its test.", "Decide what the program should do when no item passes the test");
            if (Regex.IsMatch(lastStep, @"^List\.assoc_opt\b"))
                return ("List.assoc_opt gives back None for a key the list does not have.", "Decide what the program should do for a key the list does not have");
            if (Regex.IsMatch(lastStep, @"^Hashtbl\.find_opt\b"))
                return ("Hashtbl.find_opt gives back None for a key the table does not have.", "Decide what the program should do for a key the table does not have");
            if (Regex.IsMatch(lastStep, @"^List\.nth_opt\b"))
                return ("List.nth_opt gives back None for a position there is no item at.", "Decide what the program should do for a position with no item");
            if (Regex.IsMatch(lastStep, @"^int_of_string_opt\b"))
                return ("int_of_string_opt gives back None for text that is not a whole number.", "Decide what the program should do for text that is not a whole number");
            return null;
        }

        private RootCause Cause(string name, int introduced, List<string> steps, List<string> evidence, List<int> involved, string whatToDo, List<PathStep> path) => new()
        {
            Name = name,
            Value = None,
            CrashLine = crashLine,
            IntroducedLine = introduced,
            IntroducedCode = script.Text(introduced),
            Steps = steps,
            Evidence = evidence,
            LinesInvolved = involved,
            WhatToDo = whatToDo,
            Path = path.Count > 1 ? path : [],
        };
    }
}
