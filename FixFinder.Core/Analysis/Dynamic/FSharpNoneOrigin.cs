using System.Text;
using System.Text.RegularExpressions;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Parsing;

namespace FixFinder.Core.Analysis.Dynamic;

/// <summary>
/// The root cause of an F# script stopping on None: the name that held it, the let that gave it None - which is where it went
/// wrong, as an F# name keeps the one value its let gives it unless it is mutable - and, when one of the script's own
/// functions gave it, the line of that function that gave None back.
/// </summary>
/// <remarks>
/// F# stops on None in two ways: Option.get given None throws ArgumentException, "The option value was None", and .Value read
/// from None throws NullReferenceException, None being null underneath - seen so with the .NET 10.0.400 SDK's dotnet fsi. A
/// copy of the script prints where the None could have come from, each print on a line of its own at the indentation of the
/// lines beside it, which F# reads blocks by, and followed by a # line directive numbering the next line as the script does -
/// so the line the copy stops on, and every line its error names, is the script's. What a function gives back is marked
/// where it is given: each one-line case of the match it ends with, each one-line branch of the if it ends with, or its one
/// last line - all of them, or none, so the last one the copy prints is the one the call gave back.
/// </remarks>
public static partial class FSharpNoneOrigin
{
    /// <summary>What F# says when Option.get is given None.</summary>
    public const string OptionGetMessage = "The option value was None";

    private const string Marker = BraceMissingValue.Marker;
    private const string Between = BraceMissingValue.Between;

    /// <summary>The name the copy keeps what a function gave back in while it prints whether it was None.</summary>
    private const string GivenBack = "fixFinderGave";

    /// <summary>A lower-case name not after a . - not a module's, a field's or a method's.</summary>
    private const string Name = @"(?<![\w.'])(?<name>[a-z_][\w']*)";

    /// <summary>
    /// What held None - a name, or one of the script's functions whose result was used straight away - and what the line did
    /// with it, with {0} where what held it goes. Null when the error is not one F# stops on None with, or the line does it
    /// more than once, so which time cannot be told.
    /// </summary>
    public static (string Doing, string? Name, string? CalledFunction)? Read(string? exceptionType, string? message, string line)
    {
        var masked = CodeText.Mask(line, Syntax.FSharp);

        if (exceptionType == "System.ArgumentException" && message?.StartsWith(OptionGetMessage, StringComparison.Ordinal) == true)
        {
            if (OptionGet().Matches(masked).Count != 1) return null;
            const string calls = "calls Option.get on {0}";
            if (OptionGetOnName().Match(masked) is { Success: true } given) return (calls, given.Groups["name"].Value, null);
            if (PipedToOptionGet().Match(masked) is { Success: true } piped) return (calls, piped.Groups["name"].Value, null);
            if (OptionGetOnCall().Match(masked) is { Success: true } called) return (calls, null, called.Groups["name"].Value);
            return null;
        }

        if (exceptionType == "System.NullReferenceException")
        {
            if (ValueRead().Matches(masked).Count != 1 || ValueReadFromName().Match(masked) is not { Success: true } read) return null;
            return ("reads .Value from {0}", read.Groups["name"].Value, null);
        }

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

    [GeneratedRegex(@"\.Value\b")]
    private static partial Regex ValueRead();

    [GeneratedRegex(Name + @"\.Value\b")]
    private static partial Regex ValueReadFromName();

    /// <summary>
    /// Runs a copy of the script with the places the None could have come from marked, and says where it came from - or null
    /// when the line does not show what held it, the let that gave it cannot be told from the code, or the copy does not stop
    /// the same way.
    /// </summary>
    /// <param name="calledFrom">The line of the same file the function it stopped in was called from, when the trace says so.</param>
    public static async Task<BraceTraced?> TraceAsync(string program, string file, string? typed, ParsedError error, int crashLine, int? calledFrom,
        CancellationToken cancellationToken)
    {
        if (SourceFile.Read(file) is not { } source || source.Line(crashLine) is not { } line) return null;
        if (Read(error.ExceptionType, error.Message, line) is not var (doing, name, calledFunction)) return null;

        var script = new Script(source.Lines, CodeText.MaskAll(source.Lines, Syntax.FSharp));
        var stoppedIn = script.FunctionAround(crashLine);
        if (calledFrom is { } from && stoppedIn is { } inside && inside.Header <= from && from <= inside.End) calledFrom = null;

        var copy = new Copy(source.Lines);
        Binding? binding = null;
        Function? giver = null;
        IReadOnlyList<TailSite>? givenAt = null;

        if (name is not null)
        {
            binding = script.BindingOf(name, crashLine, stoppedIn);
            if (binding is null)
            {
                // Not given a value in the function it stopped in: a parameter, given None by the call.
                if (stoppedIn is null || !stoppedIn.Parameters.Contains(name) || calledFrom is null || script.Recursive(stoppedIn) ||
                    script.RebindsBefore(name, stoppedIn.BodyStart, crashLine)) return null;
                copy.AtTheStartOf(stoppedIn, CallPrint(stoppedIn));
            }
            else
            {
                // A function that calls itself may give the name a value again in a call that ends before this one stops.
                if (stoppedIn is not null && script.Recursive(stoppedIn)) return null;
                foreach (var set in binding.Sets)
                {
                    var print = Print($"{Quoted($"{Marker} set {set.Line} ")} + {MissingOrValue(name)}");
                    if (set.Assigned is var (start, end)) copy.WrapValue(set.Line, start, end, name, print);
                    else copy.After(set.LastLine, set.Indentation, print);
                }
                giver = script.OwnFunctionGiving(binding.Right);
            }
        }
        else
        {
            giver = script.Functions.SingleOrDefault(function => function.Name == calledFunction);
            if (giver is null) return null;
        }

        if (giver is not null)
        {
            copy.AtTheStartOf(giver, CallPrint(giver));
            givenAt = script.TailSites(giver);
            foreach (var site in givenAt ?? []) copy.Wrap(site, giver.Name);
        }

        if (await FixRun.RunChangedAsync(source, copy.Lines, program, typed, cancellationToken) is not { } run) return null;
        if (run.Error is not { } stopped || stopped.LanguageId != "fsharp" || stopped.ExceptionType != error.ExceptionType ||
            stopped.Message != error.Message || LocalFixContext.OwnFrame(stopped)?.Line != crashLine) return null;

        var events = run.Lines.Select(printed => printed.Text.TrimEnd('\r', '\n'))
            .Where(text => text.StartsWith(Marker + " ", StringComparison.Ordinal))
            .Select(text => text[(Marker.Length + 1)..])
            .ToList();

        var story = new Story(script, events, crashLine, doing, error.ShortExceptionType ?? "error");
        var cause = name is null ? story.FromCall(giver!, givenAt)
            : binding is null ? story.FromParameter(name, stoppedIn!, calledFrom!.Value)
            : story.FromBinding(name, binding, stoppedIn, giver, givenAt);

        return cause is null ? null : new BraceTraced(cause, []);
    }

    /// <summary>What the copy prints as a function begins: its name, and each parameter it can name with what it was given.</summary>
    private static string CallPrint(Function function)
    {
        var shown = function.Parameters.Select(parameter => $" + {Quoted($"{Between}{parameter} = ")} + {Shown(parameter)}");
        return Print(Quoted($"{Marker} call {function.Name}") + string.Concat(shown));
    }

    /// <summary>A line to standard error, where the script's own output will not be mistaken for it.</summary>
    private static string Print(string expression) => $"eprintfn \"%s\" ({expression})";

    /// <summary>F# text in double quotes, with \ and " written as F# reads them.</summary>
    private static string Quoted(string text) =>
        "\"" + text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";

    /// <summary>"None" for None, "null" for null - both null underneath, told apart by how %A writes them - or "value".</summary>
    private static string MissingOrValue(string expression) =>
        $"(match box ({expression}) with null -> (if sprintf \"%A\" ({expression}) = \"None\" then \"None\" else \"null\") | _ -> \"value\")";

    /// <summary>The value as %A writes it, on one line.</summary>
    private static string Shown(string expression) =>
        $"((sprintf \"%A\" ({expression})).Replace(\"\\r\", \"\").Replace(\"\\n\", \" \"))";

    /// <summary>A let that gives the name a value, printed on a line of its own after it, or a mutable name's &lt;-, whose value is printed where it is given.</summary>
    /// <param name="LastLine">The line its value ends on: the let's own, or the last of those under it it runs on to.</param>
    /// <param name="Assigned">For a &lt;-, where on its line the value it gives starts and ends; null for the let.</param>
    private sealed record Set(int Line, int LastLine, string Indentation, (int Start, int End)? Assigned = null);

    /// <param name="Line">The let's line.</param>
    /// <param name="Right">What the let gives the name, its lines joined.</param>
    /// <param name="Sets">The let, then each &lt;- of a mutable name after it.</param>
    private sealed record Binding(int Line, string Right, IReadOnlyList<Set> Sets);

    /// <param name="Header">The line the function's let is on.</param>
    /// <param name="BodyStart">The first line of its body, on the line after the header's.</param>
    /// <param name="End">Its body's last line.</param>
    private sealed record Function(string Name, int Header, int BodyStart, int End, string BodyIndentation, IReadOnlyList<string> Parameters);

    /// <summary>A value the function gives back, written on one line: from <paramref name="Start"/> to the end of line <paramref name="Line"/>'s code.</summary>
    private sealed record TailSite(int Line, int Start, int End);

    /// <summary>The script's lines, as written and with their text and comments blanked.</summary>
    private sealed partial class Script(IReadOnlyList<string> lines, IReadOnlyList<string> masked)
    {
        public IReadOnlyList<Function> Functions { get; } = FunctionsOf(masked);

        public string Text(int line) => lines[line - 1].Trim();

        /// <summary>The value a site gives, as written.</summary>
        public string Value(TailSite site) => lines[site.Line - 1][site.Start..site.End].Trim();

        private static int Width(string text) => text.Length - text.TrimStart().Length;

        private bool Blank(int line) => masked[line - 1].Trim().Length == 0;

        /// <summary>The innermost function whose body the line is in, or null at the script's top level.</summary>
        public Function? FunctionAround(int line) =>
            Functions.Where(function => function.BodyStart <= line && line <= function.End).OrderByDescending(function => function.Header).FirstOrDefault();

        /// <summary>
        /// let name ... = or and name ... = with at least one parameter - () counts - ending its line, so its body is on the
        /// lines under it: those indented further than its let.
        /// </summary>
        [GeneratedRegex(@"^(?<indent>\s*)(?:let|and)\s+(?:(?:rec|inline|private|internal|public)\s+)*(?<name>[a-z_][\w']*)\s+(?<rest>[(a-z_].*)=\s*$")]
        private static partial Regex FunctionHeader();

        private static List<Function> FunctionsOf(IReadOnlyList<string> masked)
        {
            var functions = new List<Function>();
            for (var index = 0; index < masked.Count; index++)
            {
                if (FunctionHeader().Match(masked[index]) is not { Success: true } header || ParametersOf(header.Groups["rest"].Value) is not { } parameters) continue;

                var headerWidth = header.Groups["indent"].Length;
                var bodyStart = Enumerable.Range(index + 1, masked.Count - index - 1).FirstOrDefault(each => masked[each].Trim().Length > 0, -1);
                if (bodyStart < 0 || Width(masked[bodyStart]) <= headerWidth) continue;

                var end = bodyStart;
                for (var each = bodyStart + 1; each < masked.Count; each++)
                {
                    if (masked[each].Trim().Length == 0) continue;
                    if (Width(masked[each]) <= headerWidth) break;
                    end = each;
                }

                var indentation = masked[bodyStart][..Width(masked[bodyStart])];
                functions.Add(new Function(header.Groups["name"].Value, index + 1, bodyStart + 1, end + 1, indentation, parameters));
            }

            return functions;
        }

        /// <summary>
        /// The names of the parameters before the = - a name alone, or one in brackets with its type - or null when there are
        /// none, so the let gives a value, not a function. A return type, after a : outside every bracket, is left out; a
        /// parameter that is a pattern, such as (a, b), has no one name to print.
        /// </summary>
        private static List<string>? ParametersOf(string rest)
        {
            var parts = new List<string>();
            var depth = 0;
            var part = new StringBuilder();
            foreach (var character in rest)
            {
                if (character is '(' or '[' or '{') depth++;
                else if (character is ')' or ']' or '}') depth--;

                if (depth == 0 && character == ':') break;
                if (depth == 0 && char.IsWhiteSpace(character))
                {
                    if (part.Length > 0) parts.Add(part.ToString());
                    part.Clear();
                    continue;
                }

                part.Append(character);
            }

            if (part.Length > 0) parts.Add(part.ToString());
            if (parts.Count == 0 || depth != 0) return null;

            return [.. parts.Select(each => ParameterName().Match(each)).Where(found => found.Success).Select(found => found.Groups["name"].Value)];
        }

        [GeneratedRegex(@"^(?:(?<name>[a-z_][\w']*)|\(\s*(?<name>[a-z_][\w']*)\s*(?::.*)?\))$")]
        private static partial Regex ParameterName();

        /// <summary>
        /// The let that gives the name the value it has on the line - the nearest one above it in the same function, in a block
        /// the line is inside - with each &lt;- after it when the name is mutable. Null when there is none, when a pattern binds
        /// the name again between them, or when a &lt;- runs on over more than its own line, which the copy could not print after.
        /// </summary>
        public Binding? BindingOf(string name, int line, Function? stoppedIn)
        {
            var first = stoppedIn?.BodyStart ?? 1;
            var lineWidth = Width(masked[line - 1]);
            var bound = new Regex($@"^(?<indent>\s*)let\s+(?<mutable>mutable\s+)?{Regex.Escape(name)}\s*(?::[^=]+)?=(?![=>])(?<right>.*)$");

            for (var above = line - 1; above >= first; above--)
            {
                if (Blank(above)) continue;
                if (bound.Match(masked[above - 1]) is not { Success: true } let) continue;

                var width = let.Groups["indent"].Length;
                if (width > lineWidth || !InsideAll(above, line, width) || RebindsBefore(name, above + 1, line)) continue;

                var lastLine = LastLineOf(above, width);
                var right = string.Join(" ", Enumerable.Range(above, lastLine - above + 1).Select(each => each == above ? let.Groups["right"].Value : masked[each - 1]).Select(text => text.Trim()))
                    .Trim();
                var sets = new List<Set> { new(above, lastLine, let.Groups["indent"].Value) };

                if (let.Groups["mutable"].Success)
                {
                    var assigned = new Regex($@"(?<![\w.']){Regex.Escape(name)}\s*<-\s*");
                    for (var after = lastLine + 1; after < line; after++)
                    {
                        var code = masked[after - 1];
                        if (assigned.Matches(code) is not { Count: > 0 } assignments) continue;
                        if (assignments.Count > 1 || LastLineOf(after, Width(code)) != after) return null;

                        var start = assignments[0].Index + assignments[0].Length;
                        var end = code.TrimEnd().Length;
                        if (start >= end || !Balanced(code[start..end]) || NotOneValue().IsMatch(code[start..end])) return null;
                        sets.Add(new Set(after, after, "", (start, end)));
                    }
                }

                return new Binding(above, right, sets);
            }

            return null;
        }

        /// <summary>Whether no line from just after <paramref name="from"/> up to <paramref name="to"/> is indented less than <paramref name="width"/>, so the first is in a block the second is still inside.</summary>
        private bool InsideAll(int from, int to, int width) =>
            Enumerable.Range(from + 1, Math.Max(0, to - from)).All(each => Blank(each) || Width(masked[each - 1]) >= width);

        /// <summary>The last line of what starts on the line: the line itself, or the last of those under it indented further, which it runs on to.</summary>
        private int LastLineOf(int line, int width)
        {
            var last = line;
            for (var each = line + 1; each <= masked.Count; each++)
            {
                if (Blank(each)) continue;
                if (Width(masked[each - 1]) <= width) break;
                last = each;
            }

            return last;
        }

        /// <summary>Whether a case of a match, a for or a fun binds the name again on a line from <paramref name="from"/> to <paramref name="to"/>, so which value the line read cannot be told from the lets alone.</summary>
        public bool RebindsBefore(string name, int from, int to)
        {
            var rebinding = new Regex($@"^\s*\|.*(?<![\w.']){Regex.Escape(name)}(?![\w']).*->|\bfor\s+{Regex.Escape(name)}\s+in\b|\bfun\b[^>]*(?<![\w.']){Regex.Escape(name)}(?![\w'])[^>]*->");
            return Enumerable.Range(from, Math.Max(0, to - from + 1)).Any(each => rebinding.IsMatch(masked[each - 1]));
        }

        /// <summary>Whether the function calls itself, so which call the copy printed last is not told by the order alone.</summary>
        public bool Recursive(Function function) =>
            Enumerable.Range(function.BodyStart, function.End - function.BodyStart + 1).Any(line => CallTo(function.Name).IsMatch(masked[line - 1]));

        private static Regex CallTo(string name) => new($@"(?<![\w.']){Regex.Escape(name)}(?![\w'])");

        /// <summary>The one function of the script whose result the let gives: what it starts with, or the last step of a |> pipe.</summary>
        public Function? OwnFunctionGiving(string right)
        {
            var lastStep = LastStep(right);
            return Functions.Where(function => Regex.IsMatch(lastStep, $@"^{Regex.Escape(function.Name)}(?![\w'])")).Take(2).ToList() is [var one] ? one : null;
        }

        /// <summary>What a value is given by: the last step of a |> pipe, or all of it.</summary>
        public static string LastStep(string right) =>
            right.LastIndexOf("|>", StringComparison.Ordinal) is var pipe and >= 0 ? right[(pipe + 2)..].Trim() : right.Trim();

        /// <summary>
        /// Each place the function gives back a value from - the one-line cases of the match it ends with, the one-line branches
        /// of the if it ends with, or its last line alone - or null when one of them runs over more than one line, or is not a
        /// value alone, so the copy could not mark every one.
        /// </summary>
        public IReadOnlyList<TailSite>? TailSites(Function function)
        {
            var width = function.BodyIndentation.Length;
            var body = Enumerable.Range(function.BodyStart, function.End - function.BodyStart + 1).Where(line => !Blank(line)).ToList();
            var level = body.Where(line => Width(masked[line - 1]) == width).ToList();
            var start = level.LastOrDefault(line => !GoesOnFromAbove().IsMatch(masked[line - 1]));
            if (start == 0) return null;

            var text = masked[start - 1];
            var sites = new List<TailSite>();
            var after = body.Where(line => line > start).ToList();

            if (MatchHead().IsMatch(text))
            {
                foreach (var line in after)
                {
                    if (Width(masked[line - 1]) != width || CaseValue(masked[line - 1]) is not { } valueStart) return null;
                    sites.Add(Site(line, valueStart));
                }
            }
            else if (IfHead().IsMatch(text))
            {
                var branchLines = new List<int> { start };
                branchLines.AddRange(after);
                for (var index = 0; index < branchLines.Count; index++)
                {
                    var line = branchLines[index];
                    var code = masked[line - 1];
                    if (Width(code) != width) return null;

                    if (BranchHeadAlone().IsMatch(code))
                    {
                        if (index + 1 >= branchLines.Count || Width(masked[branchLines[index + 1] - 1]) <= width) return null;
                        var branch = branchLines[index + 1];
                        if (index + 2 < branchLines.Count && Width(masked[branchLines[index + 2] - 1]) > width) return null;
                        sites.Add(Site(branch, Width(masked[branch - 1])));
                        index++;
                    }
                    else if (BranchWithValue().Match(code) is { Success: true } inline && !inline.Groups["value"].Value.StartsWith("if", StringComparison.Ordinal))
                    {
                        sites.Add(Site(line, inline.Groups["value"].Index));
                    }
                    else return null;
                }

                if (!masked[branchLines[^1] - 1].TrimStart().StartsWith("else", StringComparison.Ordinal) &&
                    !(branchLines.Count >= 2 && masked[branchLines[^2] - 1].TrimStart().StartsWith("else", StringComparison.Ordinal))) return null;
            }
            else
            {
                if (after.Count > 0 || NotAValueAlone().IsMatch(text.Trim()) || OpenEnd().IsMatch(text.TrimEnd())) return null;
                sites.Add(Site(start, width));
            }

            return sites.All(site => Balanced(masked[site.Line - 1][site.Start..site.End])) && sites.Count > 0 ? sites : null;
        }

        private TailSite Site(int line, int start) => new(line, start, masked[line - 1].TrimEnd().Length);

        /// <summary>Where the value of a case - | pattern -&gt; value, on one line - starts, after the first -&gt; outside brackets; null for a line that is not one.</summary>
        private static int? CaseValue(string code)
        {
            if (!code.TrimStart().StartsWith('|') || code.TrimStart().StartsWith("|>", StringComparison.Ordinal)) return null;

            var depth = 0;
            for (var index = 0; index + 1 < code.Length; index++)
            {
                if (code[index] is '(' or '[' or '{') depth++;
                else if (code[index] is ')' or ']' or '}') depth--;
                else if (depth == 0 && code[index] == '-' && code[index + 1] == '>')
                {
                    var valueStart = index + 2;
                    while (valueStart < code.Length && code[valueStart] == ' ') valueStart++;
                    return valueStart < code.TrimEnd().Length ? valueStart : null;
                }
            }

            return null;
        }

        /// <summary>What a &lt;- gives that goes on to more than its one value: an else, a ; or a case after it.</summary>
        [GeneratedRegex(@"\belse\b|\belif\b|;|\|(?!>)|\bin\b")]
        private static partial Regex NotOneValue();

        private static bool Balanced(string code) =>
            code.Count(c => c == '(') == code.Count(c => c == ')') && code.Count(c => c == '[') == code.Count(c => c == ']') &&
            code.Count(c => c == '{') == code.Count(c => c == '}');

        /// <summary>A line that goes on with what is above it: a case, an elif or an else, or a |> step.</summary>
        [GeneratedRegex(@"^\s*(?:\||elif\b|else\b|then\b|with\b)")]
        private static partial Regex GoesOnFromAbove();

        [GeneratedRegex(@"^\s*match\b.*\bwith\s*$")]
        private static partial Regex MatchHead();

        [GeneratedRegex(@"^\s*if\b")]
        private static partial Regex IfHead();

        /// <summary>if ... then, elif ... then or else, ending its line: the branch's value is on the line under it.</summary>
        [GeneratedRegex(@"^\s*(?:(?:if|elif)\b.*\bthen|else)\s*$")]
        private static partial Regex BranchHeadAlone();

        /// <summary>if ... then value, elif ... then value or else value, on one line.</summary>
        [GeneratedRegex(@"^\s*(?:(?:if|elif)\b.*?\bthen|else)\s+(?<value>\S.*?)\s*$")]
        private static partial Regex BranchWithValue();

        /// <summary>A line that is not a value alone: a let, a loop, a block's first line, or one opening a lambda or a match.</summary>
        [GeneratedRegex(@"^(?:let|use|do|for|while|try|match|function|fun|if|elif|else|then|with|yield|return|open|module|type|member|printf|printfn|eprintf|eprintfn|failwith|raise)\b")]
        private static partial Regex NotAValueAlone();

        /// <summary>A line that goes on to the next: one ending on an operator, an = or a -&gt;, an opening bracket, or a word that needs more after it.</summary>
        [GeneratedRegex(@"(?:[=(\[{,+\-*/<>|&]|->|\b(?:then|else|with|do|in|of|and|or|not))$")]
        private static partial Regex OpenEnd();
    }

    /// <summary>The copy's lines, with what it prints put on lines of its own - each line after them numbered as the script numbers it, with a # line directive.</summary>
    private sealed class Copy(IReadOnlyList<string> original)
    {
        private readonly string[] _lines = [.. original];
        private readonly SortedDictionary<int, List<string>> _added = [];

        /// <summary>The lines to write: the script's, changed where a value given back is marked, with the added lines after those they follow.</summary>
        public IReadOnlyList<string> Lines =>
            [.. _lines.Select((text, index) => _added.TryGetValue(index + 1, out var added)
                ? text + "\n" + string.Join("\n", added) + (index + 1 < _lines.Length ? $"\n# {index + 2}" : "")
                : text)];

        /// <summary>A statement on a line of its own after the given line, at the given indentation.</summary>
        public void After(int line, string indentation, string statement)
        {
            if (!_added.TryGetValue(line, out var added)) _added[line] = added = [];
            added.Add(indentation + statement);
        }

        /// <summary>A statement on a line of its own before the function's first, at its body's indentation.</summary>
        public void AtTheStartOf(Function function, string statement) => After(function.BodyStart - 1, function.BodyIndentation, statement);

        /// <summary>The value the site gives, kept under a name while the copy prints whether it was None, then given back as it was.</summary>
        public void Wrap(TailSite site, string function) =>
            WrapValue(site.Line, site.Start, site.End, GivenBack, Print($"{Quoted($"{Marker} gave {function} {site.Line} ")} + {MissingOrValue(GivenBack)}"));

        /// <summary>The value from <paramref name="start"/> to <paramref name="end"/> of the line kept under <paramref name="name"/> while <paramref name="print"/> runs, then given as it was - so it prints only when the value is worked out.</summary>
        public void WrapValue(int line, int start, int end, string name, string print)
        {
            var text = _lines[line - 1];
            _lines[line - 1] = text[..start] + $"(let {name} = ({text[start..end]}) in {print}; {name})" + text[end..];
        }
    }

    /// <summary>What the copy printed, read into what happened, in the script's own terms.</summary>
    private sealed class Story(Script script, List<string> events, int crashLine, string doing, string errorName)
    {
        private const string None = "None";

        private string CopyStopped =>
            $"A copy of the program, printing a line wherever the None could come from, stopped on line {crashLine} with the same {errorName}.";

        private static string Code(string text) => BraceMissingValue.Code(text);

        private string Did(string what) => string.Format(doing, what);

        private string Handle(string name) =>
            $"handle None in {Code(name)} - a match with a case for Some and one for None, or Option.defaultValue - before line {crashLine} uses it";

        public RootCause? FromBinding(string name, Binding binding, Function? stoppedIn, Function? giver, IReadOnlyList<TailSite>? givenAt)
        {
            var lastSet = events.Select((said, index) => (Said: said.Split(' '), Index: index)).LastOrDefault(each => each.Said is ["set", _, _]);
            if (lastSet.Said is not ["set", var setLine, var held] || held != None || !int.TryParse(setLine, out var made)) return null;

            var steps = new List<string> { $"The program stopped on line {crashLine}: it {Did(Code(name))}, but {Code(name)} is None there." };
            var evidence = new List<string> { CopyStopped, $"{Code(name)} was None when line {crashLine} ran." };
            var involved = new List<int> { made };
            var path = new List<PathStep>();
            var inFunction = stoppedIn?.Name ?? "<module>";
            var whatToDo = $"Decide what the program should do when {Code(name)} is None, and {Handle(name)}.";

            evidence.Add(binding.Sets.Count == 1
                ? $"Line {made} gave {Code(name)} its value - an F# name keeps the value its let gives it - and it gave it None."
                : $"Line {made} was the last line to give {Code(name)} a value before line {crashLine}, and it gave it None.");

            var right = made == binding.Line ? binding.Right : script.Text(made)[(script.Text(made).IndexOf("<-", StringComparison.Ordinal) + 2)..].Trim();
            if (Regex.IsMatch(Script.LastStep(right), @"^None$"))
            {
                steps.Add($"{Code(name)} was given None on line {made}, {Code(script.Text(made))}, and nothing changed it after that.");
                path.Add(new PathStep(0, inFunction, made, $"gives {Code(name)} None"));
                whatToDo = $"Give {Code(name)} Some value on line {made}, or {Handle(name)}.";
            }
            else
            {
                steps.Add($"{Code(name)} was given None on line {made}: {Code(script.Text(made))}.");

                if (giver is not null && made == binding.Line && Gave(giver, givenAt, events.Take(lastSet.Index).ToList(), steps, evidence, involved, path, made, inFunction) is { } said)
                {
                    whatToDo = $"{said} Or {Handle(name)}.";
                }
                else if (Library(right) is var (documented, toDo))
                {
                    steps.Add(documented);
                    whatToDo = $"{toDo}, and {Handle(name)}.";
                }

                path.Add(new PathStep(0, inFunction, made, $"gives {Code(name)} None"));
            }

            path.Add(new PathStep(0, inFunction, crashLine, $"stops: it {Did(Code(name))}"));
            return Cause(name, made, steps, evidence, involved, whatToDo, path);
        }

        public RootCause? FromParameter(string name, Function stoppedIn, int calledFrom)
        {
            var call = events.LastOrDefault(said => said.StartsWith($"call {stoppedIn.Name}", StringComparison.Ordinal));
            if (call is null || !call.Split(Between).Skip(1).Contains($"{name} = None")) return null;

            var caller = script.FunctionAround(calledFrom)?.Name ?? "<module>";
            var steps = new List<string>
            {
                $"The program stopped on line {crashLine}: it {Did(Code(name))}, but {Code(name)} is None there.",
                $"{Code(name)} is a parameter of {Code(stoppedIn.Name)}, and the call on line {calledFrom}, {Code(script.Text(calledFrom))}, gave it None.",
            };
            var evidence = new List<string>
            {
                CopyStopped,
                $"{Code(name)} was None when {Code(stoppedIn.Name)} began, called from line {calledFrom}, and no line of {Code(stoppedIn.Name)} gives it a value.",
            };
            var path = new List<PathStep>
            {
                new(0, caller, calledFrom, $"calls {Code(stoppedIn.Name)}, giving {Code(name)} None"),
                new(1, stoppedIn.Name, crashLine, $"stops: it {Did(Code(name))}"),
            };

            return Cause(name, calledFrom, steps, evidence, [calledFrom], $"Make the call on line {calledFrom} give {Code(stoppedIn.Name)} Some value for {Code(name)}, or {Handle(name)}.", path);
        }

        public RootCause? FromCall(Function giver, IReadOnlyList<TailSite>? givenAt)
        {
            var steps = new List<string> { $"The program stopped on line {crashLine}: it {Did($"what {Code(giver.Name)} gave back")}, but {Code(giver.Name)} gave back None." };
            var evidence = new List<string> { CopyStopped };
            var involved = new List<int>();
            var path = new List<PathStep>();
            if (Gave(giver, givenAt, events, steps, evidence, involved, path, crashLine, script.FunctionAround(crashLine)?.Name ?? "<module>") is not { } said) return null;

            path.Add(new PathStep(0, script.FunctionAround(crashLine)?.Name ?? "<module>", crashLine, $"stops: it {Did($"what {Code(giver.Name)} gave back")}"));
            var whatToDo = $"{said} Or keep what it gives back under a name, and handle None in it - a match with a case for Some and one for None, or " +
                           $"Option.defaultValue - before line {crashLine} uses it.";
            return Cause(giver.Name, involved[0], steps, evidence, involved, whatToDo, path);
        }

        /// <summary>
        /// Which line of the function gave back the None, from the last value it gave back before the events end - followed
        /// through each of its calls of itself whose value it gave back as it was. What to do, or null when the copy did not
        /// mark every value the function gives back, or the last it gave back was not None.
        /// </summary>
        private string? Gave(Function giver, IReadOnlyList<TailSite>? givenAt, List<string> before, List<string> steps, List<string> evidence,
            List<int> involved, List<PathStep> path, int calledOn, string callerName)
        {
            if (givenAt is null) return null;

            var gaveIndex = before.FindLastIndex(said => said.StartsWith($"gave {giver.Name} ", StringComparison.Ordinal));
            if (gaveIndex < 0 || before[gaveIndex].Split(' ') is not ["gave", _, var gaveLine, var held] || held != None || !int.TryParse(gaveLine, out var returned)) return null;

            path.Add(new PathStep(0, callerName, calledOn, $"calls {Code(giver.Name)}"));

            // A value given back from a call of the function itself was given back by that call first, just before.
            var through = new List<int>();
            while (Regex.IsMatch(script.Text(returned), $@"(?<![\w.']){Regex.Escape(giver.Name)}(?![\w'])") && gaveIndex > 0 &&
                   before.FindLastIndex(gaveIndex - 1, said => said.StartsWith($"gave {giver.Name} ", StringComparison.Ordinal)) is var inner and >= 0 &&
                   before[inner].Split(' ') is ["gave", _, var innerLine, var innerHeld] && innerHeld == None && int.TryParse(innerLine, out var innerReturned))
            {
                through.Add(returned);
                (returned, gaveIndex) = (innerReturned, inner);
            }

            involved.Add(returned);
            var call = before.Take(gaveIndex).LastOrDefault(said => said.StartsWith($"call {giver.Name}", StringComparison.Ordinal));
            var given = call?.Split(Between).Skip(1).ToList() ?? [];

            steps.Add($"{Code(giver.Name)} gave back None on line {returned}: {Code(script.Text(returned))}.");
            if (through.Count > 0)
                steps.Add($"Its calls of itself gave that None back as it was, on line {string.Join(" and line ", through.Distinct())}.");
            if (givenAt.FirstOrDefault(site => site.Line == returned) is { } site && Library(script.Value(site)) is var (documented, _)) steps.Add(documented);
            if (given.Count > 0) steps.Add($"It was called with {string.Join(" and ", given)}.");

            evidence.Add($"{Code(giver.Name)}, called on line {calledOn}, gave back None from line {returned}.");
            path.Add(new PathStep(1, giver.Name, returned, "gives back None"));

            return $"Decide what {Code(giver.Name)} should give back on line {returned}, and whether its callers expect None.";
        }

        /// <summary>
        /// What FSharp.Core's documentation says of the library call that gives the value, when it is one that gives None - and
        /// what to decide; null for any other. Each was seen to give None so with the .NET 10.0.400 SDK's dotnet fsi.
        /// </summary>
        private static (string Said, string WhatToDo)? Library(string right)
        {
            var lastStep = Script.LastStep(right);
            if (Regex.Match(lastStep, @"^(?<module>List|Array|Seq)\.(?<function>tryFind|tryFindBack|tryPick)\b") is { Success: true } found)
                return ($"{found.Groups["module"].Value}.{found.Groups["function"].Value} gives back None when no item passes its test.",
                    "Decide what the program should do when no item passes the test");
            if (Regex.Match(lastStep, @"^(?<module>List|Array|Seq)\.(?<function>tryHead|tryLast)\b") is { Success: true } end)
                return ($"{end.Groups["module"].Value}.{end.Groups["function"].Value} gives back None when there are no items.",
                    "Decide what the program should do when there are no items");
            if (Regex.Match(lastStep, @"^(?<module>List|Array|Seq)\.tryItem\b") is { Success: true } item)
                return ($"{item.Groups["module"].Value}.tryItem gives back None for a position there is no item at.",
                    "Decide what the program should do for a position with no item");
            if (Regex.IsMatch(lastStep, @"^Map\.tryFind\b"))
                return ("Map.tryFind gives back None for a key the map does not have.", "Decide what the program should do for a key the map does not have");
            if (Regex.IsMatch(lastStep, @"^Option\.ofObj\b"))
                return ("Option.ofObj gives back None for null.", "Decide what the program should do when the value is null");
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
