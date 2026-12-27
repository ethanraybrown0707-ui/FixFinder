using System.Text.RegularExpressions;
using FixFinder.Core.LocalFixes;

namespace FixFinder.Core.Analysis.Dynamic;

/// <summary>
/// F#'s copy: a function's let renamed where its name is, and a let of the old name put after its last line - joined to it by
/// and, when it is a let rec, so its calls of itself pass through Axiom's function too - on a line of its own, as F# needs,
/// with a # line directive after it that has the lines below numbered as the script numbers them. Axiom's own functions go
/// before the first line of code the same way.
/// </summary>
/// <remarks>
/// A let of the script or of a module in it is read, not one inside another function or a type; and not one written inline, one
/// whose name says its types, or one that gives back a function.
/// </remarks>
internal sealed partial class FSharpGivingNothing : RenamingGivingNothing
{
    private const string None = "None";

    protected override IReadOnlyList<string> Blanked(IReadOnlyList<string> lines) => CodeText.MaskAll(lines, Syntax.FSharp);

    public override IReadOnlyList<GivesNothing> FunctionsOf(CodeLines code) =>
        Givers(new Reader(code).Definitions.Select(function => (function.Name, function.Header.Line, function.Last.Line, None, function.Places)));

    protected override IEnumerable<LineChange> ChangesTo(GivesNothing given, CodeLines code)
    {
        if (new Reader(code).Definitions.FirstOrDefault(each => each.Header.Line == given.Id) is not { } function) yield break;

        var inner = InnerName(given.Id);
        yield return new LineChange(function.Header.Line, function.Header.Column, function.Name.Length, inner);

        var parameters = string.Join(" ", Parameters(function.Arity, "axiom_"));
        var access = function.Access.Length > 0 ? function.Access + " " : "";
        yield return new LineChange(function.Last.Line, function.Last.End, 0,
            $"\n{new string(' ', function.Indentation)}{(function.IsRecursive ? "and" : "let")} {access}{function.Name} {parameters} = " +
            $"(let axiom_at = axiomCalledFrom {given.Id} \"{function.Name}\" __SOURCE_FILE__ in axiomGave {given.Id} ({inner} {parameters}) axiom_at)\n# {function.Last.Line}\n");
    }

    /// <summary>module Marks or namespace School alone on its line: what a file that says it has before all its code but an attribute or a #nowarn.</summary>
    [GeneratedRegex(@"^(?:module|namespace)\s[^=]*$")]
    private static partial Regex WholeFilesName();

    /// <summary>
    /// Axiom's functions. axiomCalledFrom reads the stack as the function of the old name is entered: the frame below it is its
    /// call - unless that is the function itself again, whose call a tail call has taken off the stack, which cannot be told. It
    /// reads it only until the function has given something, as a deep one takes long to read. axiomGave prints what the function
    /// gave the first time it gives anything but None, and gives back None in its place in the run asked to.
    /// </summary>
    protected override IEnumerable<LineChange> Helpers(CodeLines code)
    {
        var lines = Enumerable.Range(1, code.Masked.Count).ToList();
        var filesName = lines.FirstOrDefault(line => WholeFilesName().IsMatch(code.Masked[line - 1]));
        var first = lines.First(line => line > filesName && code.Masked[line - 1].Trim().Length > 0);

        yield return new LineChange(first, IndentationOf(code.Masked[first - 1]), 0,
            "let axiomGaveAlready = System.Collections.Generic.HashSet<int>()\n" +
            $"let axiomCalledFrom (id: int) (name: string) (file: string) = (if axiomGaveAlready.Contains id then {NotKnown} else " +
            "let frames = System.Diagnostics.StackTrace(true).GetFrames() |> Array.skipWhile (fun frame -> frame.GetMethod().Name <> name) |> Array.truncate 2 in " +
            $"if frames.Length < 2 || frames.[1].GetMethod().Name = name || isNull (frames.[1].GetFileName()) then {NotKnown} " +
            $"elif System.IO.Path.GetFileName(frames.[1].GetFileName()) <> System.IO.Path.GetFileName file then {CalledFromOutside} " +
            "else frames.[1].GetFileLineNumber())\n" +
            "let axiomGave (id: int) (value: 'axiom option) (at: int) : 'axiom option = " +
            "(if value.IsNone || not (axiomGaveAlready.Add id) then value else " +
            $"(eprintfn \"{Gave}%d %d %s\" id at ((sprintf \"%0A\" value).Replace(\"\\r\", \"\").Replace(\"\\n\", \" \")); " +
            $"if System.Environment.GetEnvironmentVariable \"{AskedBy}\" = string id then None else value))\n" +
            $"# {first}\n");
    }

    /// <summary>A function's let: its name, how many parameters it takes - a function keyword's one with them - and where it ends.</summary>
    /// <param name="Access">private, internal or public, when its let says one.</param>
    /// <param name="Header">Its name, where it is written.</param>
    /// <param name="Last">The last word of its body.</param>
    private sealed record Definition(string Name, int Arity, bool IsRecursive, string Access, int Indentation, MlToken Header, MlToken Last, IReadOnlyList<GivenBack> Places);

    /// <summary>
    /// Reads each function let of the script or of a module in it, and where its body ends, by where its lines start: a body
    /// gives what the last expression that starts where the body does gives, a match what each case gives, an if each branch.
    /// </summary>
    private sealed partial class Reader
    {
        /// <summary>Brackets alone: where a begin, or a type's struct or class, comes to its end is told by where its lines start.</summary>
        private static readonly Dictionary<string, string> Closers = new() { ["("] = ")", ["["] = "]", ["{"] = "}" };

        /// <summary>A word that starts what gives nothing back, or gives it another way: a let, a loop, a function given back.</summary>
        private static readonly HashSet<string> NotAValue =
            ["let", "use", "do", "for", "while", "fun", "function", "yield", "return", "open", "type", "module", "member", "begin"];

        private readonly CodeLines _code;
        private readonly MlTokens _tokens;

        public Reader(CodeLines code)
        {
            _code = code;
            _tokens = new MlTokens(code, Closers);
            var definitions = new List<Definition>();

            for (var at = 0; _tokens.Whole && at < _tokens.Count; at = _tokens.Next(at))
                if (_tokens[at] is { StartsItsLine: true, Text: "let" or "and" } && IsInAModule(_tokens[at]) && DefinitionAt(at) is { } definition) definitions.Add(definition);

            Definitions = definitions;
        }

        public IReadOnlyList<Definition> Definitions { get; }

        [GeneratedRegex(@"^\s*module\s[^=]*=\s*$")]
        private static partial Regex ModuleStart();

        /// <summary>Whether a let is the script's own or a module's: every line above that is indented less, in turn, starts a module - but for a #if or #nowarn, which can start anywhere.</summary>
        private bool IsInAModule(MlToken let)
        {
            var indentation = let.Column;

            for (var line = let.Line - 1; line >= 1 && indentation > 0; line--)
            {
                var text = _code.Masked[line - 1];
                if (text.Trim().Length == 0 || Indentation(text) >= indentation || text.TrimStart().StartsWith('#')) continue;
                if (!ModuleStart().IsMatch(text)) return false;
                indentation = Indentation(text);
            }

            return indentation == 0;
        }

        private static int Indentation(string text) => IndentationOf(text);

        private Definition? DefinitionAt(int let)
        {
            var isRecursive = _tokens.Text(let) == "and";
            var access = "";
            var name = let + 1;

            for (; _tokens.Text(name) is "rec" or "inline" or "private" or "internal" or "public" or "mutable"; name++)
            {
                if (_tokens.Text(name) is "inline" or "mutable") return null;
                if (_tokens.Text(name) == "rec") isRecursive = true;
                else access = _tokens.Text(name);
            }

            var end = EndOf(let);
            if (_tokens.Find("=", name, end) is not { } equals || equals + 1 >= end || ParametersOf(name, equals) is not { } written) return null;

            var isFunctionKeyword = _tokens.Text(equals + 1) == "function";
            var arity = written + (isFunctionKeyword ? 1 : 0);
            if (arity == 0 || IsPartlyUnseen(let, end)) return null;

            var places = new List<GivenBack>();
            if (isFunctionKeyword) Cases(equals + 2, end, places);
            else Body(equals + 1, end, places);

            return new Definition(_tokens.Text(name), arity, isRecursive, access, _tokens[let].Column, _tokens[name], _tokens[end - 1], places);
        }

        /// <summary>
        /// Whether a let holds text between three quotes, which is blanked whole, so where the let ends cannot be told by its
        /// words - or an #if or #else, whose lines may not be in the program.
        /// </summary>
        private bool IsPartlyUnseen(int let, int end)
        {
            var linesAfter = end < _tokens.Count ? _tokens[end].Line - 1 : _code.Written.Count;
            return _code.Written.Take(linesAfter).Skip(_tokens[let].Line - 1).Any(text => text.Contains("\"\"\"", StringComparison.Ordinal))
                || _tokens.Text(end) == "#" && _tokens.Text(end + 1) is "if" or "else";
        }

        /// <summary>The token after a let's last: the next that starts a line no further in than the let does - but not a case, whose | can be under the let.</summary>
        private int EndOf(int let)
        {
            var at = let + 1;
            while (at < _tokens.Count && !(_tokens[at] is { StartsItsLine: true } token && token.Column <= _tokens[let].Column && !(token.Text == "|" && token.Column == _tokens[let].Column)))
                at = _tokens.Next(at);

            return at;
        }

        /// <summary>
        /// How many parameters are written between a function's name and its =, before its type if it has one - or null for a
        /// let of a pattern or an operator, a name that says its types, and a function that gives back a function.
        /// </summary>
        private int? ParametersOf(int name, int equals)
        {
            if (!(char.IsLetter(_tokens.Text(name)[0]) || _tokens.Text(name)[0] == '_' && _tokens.Text(name).Length > 1)) return null;

            var count = 0;
            for (var at = name + 1; at < equals; at = _tokens.Next(at))
            {
                var text = _tokens.Text(at);
                if (text == ":") return _tokens.Find("->", at, equals) is null ? count : null;
                var isAnAttribute = text == "[" && _tokens.Text(at + 1).StartsWith('<');
                if (isAnAttribute || _tokens.ClosingOf(at) is null && !char.IsLetterOrDigit(text[0]) && text[0] is not ('_' or '"' or '\'') || text is "as" or "begin") return null;
                count++;
            }

            return count;
        }

        /// <summary>What the expressions from one token to before another give: what the last that starts where the first does gives.</summary>
        private void Body(int from, int to, List<GivenBack> places)
        {
            if (from >= to) return;

            var column = _tokens[from].Column;
            var last = from;
            for (var at = _tokens.Next(from); at < to; at = _tokens.Next(at))
                if (_tokens[at].StartsItsLine && _tokens[at].Column == column && !GoesOnFromAbove(at)) last = at;

            // A |> or another sign under where the expression starts takes the whole of it: what is given back is what comes out.
            for (var at = _tokens.Next(last); at < to; at = _tokens.Next(at))
            {
                if (!_tokens[at].StartsItsLine || _tokens[at].Column > column || !IsASign(_tokens.Text(at))) continue;
                places.Add(Something(last));
                return;
            }

            switch (_tokens.Text(last))
            {
                case "if":
                    If(last, to, places);
                    return;
                case "match" when WithOf(last, to) is { } with:
                    Cases(with + 1, to, places);
                    return;
                case "try" when WithOf(last, to) is { } with:
                    Body(last + 1, with, places);
                    if (_tokens.Text(with) == "with") Cases(with + 1, to, places);
                    return;
                default:
                    Value(last, to, places);
                    return;
            }
        }

        /// <summary>A word or a sign that starts a line in the middle of an expression.</summary>
        private bool GoesOnFromAbove(int at) => _tokens.Text(at) is "|" or "elif" or "else" or "then" or "with" or "finally" || IsASign(_tokens.Text(at));

        /// <summary>A sign that joins what is before it to what is after it: |&gt;, +, &amp;&amp; - not a case's |.</summary>
        private static bool IsASign(string text) => text != "|" && !char.IsLetterOrDigit(text[0]) && text[0] is not ('_' or '"' or '\'' or '(' or '[' or '{' or ')' or ']' or '}' or ';' or '#');

        private GivenBack Something(int at) => new(_tokens[at].Line, _tokens[at].Column, null, null);

        /// <summary>
        /// The with or finally of the match or try at a token: one inside it that has none of its own yet takes the next first.
        /// </summary>
        private int? WithOf(int opener, int to)
        {
            var waiting = 1;
            for (var at = opener + 1; at < to; at = _tokens.Next(at))
            {
                if (_tokens.Text(at) is "match" or "try") waiting++;
                else if (_tokens.Text(at) is "with" or "finally" && --waiting == 0) return at;
            }

            return null;
        }

        /// <summary>
        /// An if gives what each branch gives; one with no else gives nothing a caller can use. An else or an elif that starts a
        /// line is for the innermost if that starts no further in than it does.
        /// </summary>
        private void If(int start, int to, List<GivenBack> places)
        {
            var branches = new List<(int From, int To)>();
            var open = new List<int> { _tokens[start].Column };
            var branch = -1;

            for (var at = start + 1; at < to; at = _tokens.Next(at))
            {
                var word = _tokens.Text(at);
                if (word == "then" && open.Count == 1) branch = at + 1;
                else if (word == "if") open.Add(_tokens[at].Column);
                else if (word is "else" or "elif")
                {
                    while (_tokens[at].StartsItsLine && open.Count > 1 && open[^1] > _tokens[at].Column) open.RemoveAt(open.Count - 1);

                    var isElseIf = word == "else" && _tokens.Text(at + 1) == "if" && _tokens[at + 1].Line == _tokens[at].Line;
                    if (open.Count == 1)
                    {
                        if (branch < 0) return;
                        branches.Add((branch, at));

                        if (word == "else" && !isElseIf)
                        {
                            foreach (var (from, before) in branches) Body(from, before, places);
                            Body(at + 1, to, places);
                            return;
                        }

                        branch = -1;
                    }
                    else if (word == "else" && !isElseIf) open.RemoveAt(open.Count - 1);

                    if (isElseIf) at++;
                }
            }
        }

        /// <summary>
        /// The cases of a match, a try or a function, pattern -&gt; value, each giving what its value gives. One on a line of its
        /// own starts under the first that does; on one line, each | before a match inside a value starts another.
        /// </summary>
        private void Cases(int from, int to, List<GivenBack> places)
        {
            int? column = null;
            for (var at = from; at < to && column is null; at = _tokens.Next(at))
                if (_tokens[at] is { Text: "|", StartsItsLine: true }) column = _tokens[at].Column;

            var starts = new List<int> { from };
            for (var at = from + 1; at < to; at = _tokens.Next(at))
                if (_tokens[at] is { Text: "|", StartsItsLine: true } && _tokens[at].Column == column) starts.Add(at);

            for (var each = 0; each < starts.Count; each++)
            {
                var end = each + 1 < starts.Count ? starts[each + 1] : to;
                for (var at = starts[each]; at < end && _tokens.Find("->", at, end) is { } arrow;)
                {
                    var next = NextCaseOnTheLine(arrow + 1, end);
                    Body(arrow + 1, next, places);
                    at = next;
                }
            }
        }

        /// <summary>The | that starts another case after a value on one line - or where the values end, when a match in this one would have it.</summary>
        private int NextCaseOnTheLine(int from, int end)
        {
            for (var at = from; at < end && _tokens.Text(at) is not ("match" or "function" or "try"); at = _tokens.Next(at))
                if (_tokens.Text(at) == "|") return at;

            return end;
        }

        /// <summary>None, brackets around an expression, or a value.</summary>
        private void Value(int from, int to, List<GivenBack> places)
        {
            if (NotAValue.Contains(_tokens.Text(from)) || _tokens.Find(";", from, to) is not null) return;

            if (_tokens.Text(from) == "(" && _tokens.ClosingOf(from) == to - 1 && to - 1 > from + 1) Body(from + 1, to - 1, places);
            else places.Add(to == from + 1 && _tokens.Text(from) == None ? Something(from) with { Missing = None } : Something(from));
        }
    }
}
