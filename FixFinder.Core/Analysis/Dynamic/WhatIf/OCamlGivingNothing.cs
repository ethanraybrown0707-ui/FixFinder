using System.Text.RegularExpressions;
using FixFinder.Core.LocalFixes;

namespace FixFinder.Core.Analysis.Dynamic;

/// <summary>
/// OCaml's copy: a function's let renamed where its name is, a let of the old name put after its last word - joined to it by
/// and, when it is a let rec, so its calls of itself pass through Axiom's function too - and Axiom's own two before the
/// file's first line of code.
/// </summary>
/// <remarks>
/// A let at the start of a line is read, not one inside another function or a module of its own; and not one with a labelled
/// or an optional parameter, or a pattern of more than one part outside brackets. OCaml does not keep a value's type as the
/// program runs, so what a call gave back cannot be written out: it is said to be Some _, OCaml's own pattern for any value.
/// </remarks>
internal sealed partial class OCamlGivingNothing : RenamingGivingNothing
{
    private const string None = "None";

    /// <summary>Text written {|between these|}, or {id|with a name|id}, whose inside is not blanked.</summary>
    [GeneratedRegex(@"\{[a-z_]*\|")]
    private static partial Regex QuotedText();

    protected override IReadOnlyList<string> Blanked(IReadOnlyList<string> lines) => CodeText.MaskAll(lines, Syntax.OCaml);

    public override IReadOnlyList<GivesNothing> FunctionsOf(CodeLines code) =>
        Givers(Definitions(code).Select(function => (function.Name, function.Header.Line, function.Last.Line, None, function.Places)));

    private static IReadOnlyList<Definition> Definitions(CodeLines code) => code.Masked.Any(QuotedText().IsMatch) ? [] : new Reader(code).Definitions;

    protected override IEnumerable<LineChange> ChangesTo(GivesNothing given, CodeLines code)
    {
        if (Definitions(code).FirstOrDefault(each => each.Header.Line == given.Id) is not { } function) yield break;

        var inner = InnerName(given.Id);
        yield return new LineChange(function.Header.Line, function.Header.Column, function.Name.Length, inner);

        var parameters = string.Join(" ", Parameters(function.Arity, "axiom_"));
        yield return new LineChange(function.Last.Line, function.Last.End, 0,
            $"{(function.IsRecursive ? " and" : ";; let")} {function.Name} {parameters} = let axiom_at = axiom_called_from __POS__ in " +
            $"axiom_gave {given.Id} ({inner} {parameters}) axiom_at{(function.IsRecursive ? "" : ";;")}");
    }

    /// <summary>
    /// Axiom's functions. axiom_called_from is given the place it is called at, in the function of the old name, and reads the
    /// stack: the place below that one is the function's call - unless that is in the same function again, whose call a tail
    /// call has taken off the stack, which cannot be told. axiom_gave prints what the function gave the first time it gives
    /// anything but None, and gives back None in its place in the run asked to.
    /// </summary>
    protected override IEnumerable<LineChange> Helpers(CodeLines code) =>
    [
        AtTheStart(code,
            "let axiom_gave_already : int list ref = ref [];; " +
            "let axiom_called_from (file, line, column, _) = " +
            $"let in_axioms place = place.Stdlib.Printexc.line_number = line && place.Stdlib.Printexc.start_char >= column - {"axiom_called_from ".Length} in " +
            "let rec below places = match places with " +
            "own :: caller :: _ when in_axioms own -> " +
            $"if in_axioms caller then {NotKnown} " +
            $"else if Stdlib.Filename.basename caller.Stdlib.Printexc.filename <> Stdlib.Filename.basename file then {CalledFromOutside} " +
            "else caller.Stdlib.Printexc.line_number " +
            $"| _ :: rest -> below rest | [] -> {NotKnown} in " +
            "match Stdlib.Printexc.backtrace_slots (Stdlib.Printexc.get_callstack 16) with " +
            $"None -> {NotKnown} | Some slots -> below (Stdlib.List.filter_map Stdlib.Printexc.Slot.location (Stdlib.Array.to_list slots));; " +
            "let axiom_gave id value at = match value with " +
            "None -> value | Some _ when Stdlib.List.mem id !axiom_gave_already -> value " +
            "| Some _ -> axiom_gave_already := id :: !axiom_gave_already; " +
            $"Stdlib.prerr_endline (\"{Gave}\" ^ Stdlib.string_of_int id ^ \" \" ^ Stdlib.string_of_int at ^ \" Some _\"); " +
            $"if Stdlib.Sys.getenv_opt \"{AskedBy}\" = Some (Stdlib.string_of_int id) then None else value;; "),
    ];

    /// <summary>A function's let: its name, how many parameters it takes - a function keyword's one with them - and where it ends.</summary>
    /// <param name="Header">Its name, where it is written.</param>
    /// <param name="Last">The last word of its body.</param>
    private sealed record Definition(string Name, int Arity, bool IsRecursive, MlToken Header, MlToken Last, IReadOnlyList<GivenBack> Places);

    /// <summary>
    /// Reads each function let at the start of a line, and where its body ends, as OCaml's grammar has it: a let's value is
    /// what follows its in, a sequence's what follows its last ;, a match's each case's, and an if's each branch's.
    /// </summary>
    private sealed class Reader
    {
        private static readonly Dictionary<string, string> Closers = new()
        {
            ["("] = ")", ["["] = "]", ["{"] = "}", ["begin"] = "end", ["struct"] = "end", ["sig"] = "end", ["object"] = "end", ["do"] = "done",
        };

        /// <summary>What an expression stops before.</summary>
        private static readonly HashSet<string> Stops =
            [";", ";;", ")", "]", "}", "end", "done", "in", "and", "|", "with", "then", "else"];

        /// <summary>What starts a part of the file that is not a let, when it starts a line.</summary>
        private static readonly HashSet<string> OtherParts = ["type", "module", "open", "exception", "external", "include", "class", "val"];

        private readonly MlTokens _tokens;

        public Reader(CodeLines code)
        {
            _tokens = new MlTokens(code, Closers);
            var definitions = new List<Definition>();

            for (var at = 0; _tokens.Whole && at < _tokens.Count;)
                at = IsATopLet(at) ? AfterLet(at, definitions) : _tokens.Next(at);

            Definitions = definitions;
        }

        public IReadOnlyList<Definition> Definitions { get; }

        private bool IsATopLet(int at) => _tokens.Text(at) == "let" && _tokens[at].Column == 0;

        private bool Stopped(int at) =>
            at >= _tokens.Count || Stops.Contains(_tokens.Text(at)) || IsATopLet(at) || _tokens[at].StartsItsLine && OtherParts.Contains(_tokens.Text(at));

        /// <summary>Reads a let at the start of a line, with each and after it, and says where the next part of the file starts.</summary>
        private int AfterLet(int let, List<Definition> definitions)
        {
            var isRecursive = _tokens.Text(let + 1) == "rec";
            var name = let + (isRecursive ? 2 : 1);

            for (var isFirst = true; ; isFirst = false)
            {
                if (EqualsAfter(name) is not { } equals) return Math.Max(name, let + 1);

                var places = new List<GivenBack>();
                var isFunctionKeyword = _tokens.Text(equals + 1) == "function";
                var end = isFunctionKeyword ? Cases(equals + 2, places) : Sequence(equals + 1, places);
                var goesOn = _tokens.Text(end) == "and";

                // Lets joined by and without rec are not in each other's reach, so another between them would not be either; and
                // one that ends at an in is part of an expression written from the start of a line.
                if (end > equals + 1 && _tokens.Text(end) != "in" && (isRecursive || isFirst && !goesOn) && ParametersOf(name, equals) is { } written && written + (isFunctionKeyword ? 1 : 0) is var arity and > 0)
                    definitions.Add(new Definition(_tokens.Text(name), arity, isRecursive, _tokens[name], _tokens[end - 1], places));

                if (!goesOn) return Math.Max(end, let + 1);
                name = end + 1;
            }
        }

        /// <summary>The = a let gives its value after - or null when another part of the file starts first.</summary>
        private int? EqualsAfter(int from)
        {
            for (var at = from; at < _tokens.Count && !(at > from && IsATopLet(at)); at = _tokens.Next(at))
                if (_tokens.Text(at) == "=") return at;

            return null;
        }

        /// <summary>
        /// How many parameters are written between a function's name and its =, before its type if it has one - or null for a
        /// let of a pattern or an operator, a labelled or optional parameter, and a function that gives back a function.
        /// </summary>
        private int? ParametersOf(int name, int equals)
        {
            if (!IsAName(_tokens.Text(name))) return null;

            var count = 0;
            for (var at = name + 1; at < equals; at = _tokens.Next(at))
            {
                var text = _tokens.Text(at);
                if (text == ":") return _tokens.Find("->", at, equals) is null ? count : null;
                if (_tokens.ClosingOf(at) is null && !char.IsLetterOrDigit(text[0]) && text[0] is not ('_' or '"' or '\'') || text is "as" or "begin") return null;
                count++;
            }

            return count;
        }

        private static bool IsAName(string text) => text.Length > 0 && (char.IsLower(text[0]) || text[0] == '_' && text.Length > 1);

        /// <summary>Expressions with ; between them, which give what the last gives: the places it does, and the token after it.</summary>
        private int Sequence(int from, List<GivenBack> places)
        {
            for (var at = from; ; at++)
            {
                var ofThis = new List<GivenBack>();
                at = Expression(at, ofThis);
                if (_tokens.Text(at) == ";" && !Stopped(at + 1)) continue;

                places.AddRange(ofThis);
                return _tokens.Text(at) == ";" ? at + 1 : at;
            }
        }

        private int Expression(int at, List<GivenBack> places)
        {
            if (Stopped(at)) return at;

            var elsewhere = new List<GivenBack>();
            switch (_tokens.Text(at))
            {
                case "if":
                    return If(at, places);
                case "match":
                    return Expected("with", Sequence(at + 1, elsewhere)) is { } cases ? Cases(cases, places) : _tokens.Count;
                case "try":
                    return Expected("with", Sequence(at + 1, places)) is { } handlers ? Cases(handlers, places) : _tokens.Count;
                case "function":
                    return Cases(at + 1, elsewhere);
                case "fun":
                    return _tokens.Find("->", at, _tokens.Count) is { } arrow ? Sequence(arrow + 1, elsewhere) : _tokens.Count;
                case var word when IsLet(word):
                    return Let(at, places);
                default:
                    return Value(at, places);
            }
        }

        private static bool IsLet(string word) => word == "let" || word.StartsWith("let", StringComparison.Ordinal) && !char.IsLetterOrDigit(word[^1]) && word[^1] is not ('_' or '\'');

        /// <summary>The token after the word that has to come here, or null when another does.</summary>
        private int? Expected(string word, int at) => _tokens.Text(at) == word ? at + 1 : null;

        /// <summary>let name = value in what it gives; let* and its like give what their sign makes of that, which is not read.</summary>
        private int Let(int let, List<GivenBack> places)
        {
            var elsewhere = new List<GivenBack>();
            int at;

            if (_tokens.Text(let + 1) is "open" or "open!" or "module" or "exception")
            {
                at = _tokens.Find("in", let, _tokens.Count) ?? _tokens.Count;
            }
            else
            {
                at = let;
                do
                {
                    if (EqualsAfter(at + 1) is not { } equals) return _tokens.Count;
                    at = Sequence(equals + 1, elsewhere);
                } while (_tokens.Text(at).StartsWith("and", StringComparison.Ordinal));
            }

            return Expected("in", at) is { } body ? Sequence(body, _tokens.Text(let) == "let" ? places : elsewhere) : _tokens.Count;
        }

        /// <summary>An if gives what its branches give; one with no else gives nothing a caller can use.</summary>
        private int If(int at, List<GivenBack> places)
        {
            var branches = new List<GivenBack>();
            if (Expected("then", Sequence(at + 1, [])) is not { } then) return _tokens.Count;

            var afterThen = Expression(then, branches);
            if (_tokens.Text(afterThen) != "else") return afterThen;

            var afterElse = Expression(afterThen + 1, branches);
            places.AddRange(branches);
            return afterElse;
        }

        /// <summary>The cases of a match, a try or a function, pattern -&gt; value, each giving what its value gives.</summary>
        private int Cases(int from, List<GivenBack> places)
        {
            var at = _tokens.Text(from) == "|" ? from + 1 : from;

            while (_tokens.Find("->", at, _tokens.Count) is { } arrow)
            {
                at = Sequence(arrow + 1, places);
                if (_tokens.Text(at) != "|") return at;
                at++;
            }

            return _tokens.Count;
        }

        /// <summary>Anything else: None, brackets around an expression, or a value - which takes in the whole of a let, a match, a fun or an if inside it.</summary>
        private int Value(int from, List<GivenBack> places)
        {
            var at = from;
            while (!Stopped(at))
                at = at > from && (_tokens.Text(at) is "if" or "match" or "try" or "function" or "fun" || IsLet(_tokens.Text(at))) ? Expression(at, []) : _tokens.Next(at);

            if (_tokens.Text(from) is "(" or "begin" && _tokens.ClosingOf(from) == at - 1 && at - 1 > from + 1)
            {
                var inside = new List<GivenBack>();
                if (Sequence(from + 1, inside) == at - 1)
                {
                    places.AddRange(inside);
                    return at;
                }
            }

            places.Add(new GivenBack(_tokens[from].Line, _tokens[from].Column, null, at == from + 1 && _tokens.Text(from) == None ? None : null));
            return at;
        }
    }
}
