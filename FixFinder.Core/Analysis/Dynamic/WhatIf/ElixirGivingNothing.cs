using System.Text.RegularExpressions;
using FixFinder.Core.LocalFixes.Rules;
using FixFinder.Core.PreciseFixes.Rules;

namespace FixFinder.Core.Analysis.Dynamic;

/// <summary>
/// Elixir's copy. A function gives back what its last expression gives, so there is no return to pass a value through: each
/// clause of the function is renamed instead, on the line it is written on, and a function of the old name and number of
/// parameters, put on the line the last clause ends on, passes whatever the renamed clauses give back through Axiom's own
/// function. So the first call to give back a value is told as the program runs, whichever clause and branch gave it, as it
/// is for the languages whose returns are passed through one by one. Axiom's functions are put in a module of their own
/// before the program's first line of code, which a script runs before any line that calls them.
/// </summary>
/// <remarks>
/// Which functions are tried is read from where their clauses end: the last expression of a clause, and of each branch of an
/// if, unless, case or cond it ends with. One with nil written where one ends, and something else where another ends, is
/// tried. Nothing more is guessed of what a clause gives back: a nil it gives without one written - an if with no else, a
/// library call - is not said to be one of its places.
/// </remarks>
internal sealed partial class ElixirGivingNothing(BraceDialect dialect) : GivingNothing(dialect)
{
    public override GivingBack GivesBack { get; } = new(["nil"]);

    /// <summary>The name a function's renamed clauses are given in the copy, by the function's number.</summary>
    private static string InnerName(int id) => $"axiom_inner_{id}";

    /// <summary>One clause of a function: def or defp, its name and number of parameters, and where it is written.</summary>
    /// <param name="Header">The line its def is on.</param>
    /// <param name="NameColumn">Where its name starts on that line.</param>
    /// <param name="End">The line it ends on: its end, or its header's for one written on one line.</param>
    /// <param name="OneLineValue">What a clause written on one line, <c>def name(...), do: value</c>, gives back, and where on the line it starts - or null.</param>
    private sealed record Clause(string Kind, string Name, int Arity, int Header, int NameColumn, int End, (string Text, int Column)? OneLineValue);

    /// <summary>A function: its clauses in the order written, all in one module, of one name and number of parameters.</summary>
    private sealed record ElixirFunction(string Kind, string Name, int Arity, IReadOnlyList<Clause> Clauses)
    {
        /// <summary>What the copy knows it by: the line of its first clause.</summary>
        public int Id => Clauses[0].Header;

        public int End => Clauses[^1].End;
    }

    [GeneratedRegex(@"^\s*(?<kind>defp?)\s+(?<name>[a-z_]\w*[?!]?)(?![\w?!])")]
    private static partial Regex ClauseStart();

    [GeneratedRegex(@"^\s*defmodule\b")]
    private static partial Regex ModuleStart();

    /// <summary>What follows a clause's parameters when its body is a block: a guard or not, then do at the line's end.</summary>
    [GeneratedRegex(@"^(?:\s*when\b.*?)?\s*(?<![\w:])do\s*$")]
    private static partial Regex OpensItsBody();

    /// <summary>An attribute line above a clause: @doc, @spec, @impl.</summary>
    [GeneratedRegex(@"^\s*@(?<name>\w+)")]
    private static partial Regex Attribute();

    [GeneratedRegex(@"^\s*(?:if|unless)\b")]
    private static partial Regex IfOrUnless();

    [GeneratedRegex(@"^\s*(?:case|cond)\b")]
    private static partial Regex CaseOrCond();

    [GeneratedRegex(@"^\s*else\s*$")]
    private static partial Regex ElseAlone();

    /// <summary>A line of a def's body that begins one of the parts a def can have after its do: what ends that body.</summary>
    [GeneratedRegex(@"^\s*(?<part>rescue|catch|after|else)\b")]
    private static partial Regex PartOfADef();

    /// <summary>A line whose code ends where an expression goes on to the next line.</summary>
    [GeneratedRegex(@"(?:[-+*/<>=&|.,(\[{\\]|(?<![\w:])(?:and|or|not|in|when|do:|else:))\s*$")]
    private static partial Regex GoesOnAfter();

    /// <summary>A line whose code starts in the middle of an expression: a pipe, an operator or a word that joins two values.</summary>
    [GeneratedRegex(@"^\s*(?:\|>|[-+*/<>=&|.,]|(?:and|or|when|in|do)\b)")]
    private static partial Regex GoesOnFromAbove();

    /// <summary>name = value: what it gives back is the value, which this does not read further.</summary>
    [GeneratedRegex(@"^[a-z_]\w*\s*=(?![=~>])")]
    private static partial Regex Binds();

    /// <summary>if or unless written on one line with its keywords: if ready, do: a, else: b - or if(ready, do: a, else: b).</summary>
    [GeneratedRegex(@"^(?:if|unless)(?:\s+|\()")]
    private static partial Regex KeywordIf();

    public override IReadOnlyList<GivesNothing> FunctionsOf(IReadOnlyList<string> lines, BraceCode code)
    {
        var givers = new List<GivesNothing>();

        foreach (var function in FunctionsIn(code.Masked))
        {
            var places = function.Clauses.SelectMany(clause => PlacesOf(clause, code.Masked)).OrderBy(place => place.Line).ToList();
            if (!places.Any(place => place.Missing is not null) || !places.Any(place => place.Missing is null)) continue;

            givers.Add(new GivesNothing(new BraceFunction(function.Name, function.Id, function.End, []), "", "nil", places));
        }

        return givers;
    }

    public override string AsWritten(string said, BraceCode code)
    {
        var names = FunctionsIn(code.Masked).ToDictionary(function => InnerName(function.Id), function => function.Name);
        return InnerNames().Replace(said, inner => names.GetValueOrDefault(inner.Value, inner.Value));
    }

    [GeneratedRegex(@"\baxiom_inner_\d+\b")]
    private static partial Regex InnerNames();

    protected override (string Before, string After) Passing(GivesNothing function) => ("", "");

    /// <summary>Each clause renamed where its name is, and the function of the old name put after the last, on the line it ends on.</summary>
    protected override IEnumerable<LineChange> ChangesTo(GivesNothing given, IReadOnlyList<string> lines, BraceCode code)
    {
        if (FunctionsIn(code.Masked).FirstOrDefault(function => function.Id == given.Id) is not { } function) yield break;

        var inner = InnerName(function.Id);
        foreach (var clause in function.Clauses) yield return new LineChange(clause.Header, clause.NameColumn, clause.Name.Length, inner);

        var parameters = string.Join(", ", Enumerable.Range(1, function.Arity).Select(number => $"axiom_{number}"));
        var lastLine = code.Masked[function.End - 1];
        yield return new LineChange(function.End, lastLine.TrimEnd().Length, 0,
            $"; {function.Kind} {function.Name}({parameters}) do axiom_at = AxiomWhatIf.called_from(__MODULE__, :{function.Name}, {function.Arity}, __ENV__.file); " +
            $"AxiomWhatIf.gave({function.Id}, {inner}({parameters}), axiom_at) end");
    }

    /// <summary>
    /// Axiom's module. called_from reads the stack as the function of the old name is entered: the frame below it is its call -
    /// unless that is the function itself again, whose call a tail call has taken off the stack, which cannot be told. gave
    /// prints what the function gave the first time it gives anything but nil, and gives back nil in its place in the run asked to.
    /// </summary>
    protected override IEnumerable<LineChange> Helpers(IReadOnlyList<string> lines, BraceCode code) =>
    [
        AtTheStart(code,
            "defmodule AxiomWhatIf do " +
            "def called_from(module, name, arity, file) do {:current_stacktrace, frames} = Process.info(self(), :current_stacktrace); " +
            "case Enum.drop_while(frames, fn {frame_module, _, _, _} -> frame_module in [Process, AxiomWhatIf] end) do " +
            $"[_, {{^module, ^name, ^arity, _}} | _] -> {NotKnown}; " +
            "[_, {_, _, _, at} | _] -> if Path.basename(to_string(Keyword.get(at, :file, \"\"))) == Path.basename(file), " +
            $"do: Keyword.get(at, :line, {NotKnown}), else: {CalledFromOutside}; " +
            $"_ -> {NotKnown} end end; " +
            "def gave(id, value, at) do if is_nil(value) or :persistent_term.get({AxiomWhatIf, id}, false) do value else " +
            ":persistent_term.put({AxiomWhatIf, id}, true); " +
            $"IO.puts(:stderr, \"{Gave}\" <> Integer.to_string(id) <> \" \" <> Integer.to_string(at) <> \" \" <> String.replace(inspect(value), \"\\n\", \" \")); " +
            $"if System.get_env(\"{AskedBy}\") == Integer.to_string(id), do: nil, else: value end end end; "),
    ];

    /// <summary>
    /// Every function of the file whose clauses can all be read and renamed: each in a module, not inside another block, with no
    /// parameter given a default (\\), and none an @impl names - a callback renamed would no longer be its behaviour's. One name
    /// with a clause that cannot be read leaves out every function of that name in its module.
    /// </summary>
    private IReadOnlyList<ElixirFunction> FunctionsIn(IReadOnlyList<string> masked)
    {
        var openBlocks = new Stack<(int Line, bool IsModule)>();
        var clauses = new List<(int Module, Clause Clause)>();
        var leftOut = new HashSet<(int Module, string Name)>();

        for (var index = 0; index < masked.Count; index++)
        {
            var text = masked[index];
            if (ClauseStart().Match(text) is { Success: true } start)
            {
                var module = openBlocks.TryPeek(out var innermost) && innermost.IsModule ? innermost.Line : 0;
                var name = start.Groups["name"].Value;
                if (module > 0 && !NamedByAnImpl(masked, index) && ClauseAt(start, masked, index) is { } clause) clauses.Add((module, clause));
                else leftOut.Add((module, name));
            }

            var opened = Dialect.BlocksOpened(text);
            for (var each = 0; each < opened; each++) openBlocks.Push((index + 1, ModuleStart().IsMatch(text)));
            for (var each = 0; each > opened && openBlocks.Count > 0; each--) openBlocks.Pop();
        }

        return
        [
            .. clauses
                .Where(written => !leftOut.Contains((written.Module, written.Clause.Name)))
                .GroupBy(written => (written.Module, written.Clause.Name, written.Clause.Arity))
                .Select(group => group.Select(written => written.Clause).ToList())
                .Where(group => group.All(clause => clause.Kind == group[0].Kind))
                .Select(group => new ElixirFunction(group[0].Kind, group[0].Name, group[0].Arity, group))
                .OrderBy(function => function.Id),
        ];
    }

    /// <summary>Whether an @impl is among the attributes written straight above a clause.</summary>
    private static bool NamedByAnImpl(IReadOnlyList<string> masked, int index)
    {
        for (var above = index - 1; above >= 0; above--)
        {
            if (masked[above].Trim().Length == 0) continue;
            if (Attribute().Match(masked[above]) is not { Success: true } attribute) return false;
            if (attribute.Groups["name"].Value == "impl") return true;
        }

        return false;
    }

    /// <summary>The clause whose def a line starts with - or null for one written over more than one line before its body, or with a default.</summary>
    private Clause? ClauseAt(Match start, IReadOnlyList<string> masked, int index)
    {
        var text = masked[index];
        var after = start.Index + start.Length;
        var parameters = "";

        var rest = text[after..];
        if (rest.TrimStart().StartsWith('('))
        {
            var opening = after + (rest.Length - rest.TrimStart().Length);
            if (Brackets.ClosingParenthesis(text, opening) is not { } closing) return null;
            parameters = text[(opening + 1)..closing];
            after = closing + 1;
        }

        if (parameters.Contains(@"\\", StringComparison.Ordinal)) return null;

        var arity = parameters.Trim().Length == 0 ? 0 : OutsideBrackets(parameters).Count(at => parameters[at] == ',') + 1;
        var kind = start.Groups["kind"].Value;
        var name = start.Groups["name"];
        var tail = text[after..];

        if (OpensItsBody().IsMatch(tail))
            return Dialect.BlockEnd(masked, index) is { } end ? new Clause(kind, name.Value, arity, index + 1, name.Index, end + 1, null) : null;

        var goesOn = NextCodeLine(masked, index + 1) is { } next && GoesOnFromAbove().IsMatch(masked[next]);
        if (goesOn) return null;

        // def name(...) alone: the head Elixir lets a function's clauses have above them, which gives nothing back.
        if (tail.Trim().Length == 0) return new Clause(kind, name.Value, arity, index + 1, name.Index, index + 1, null);

        // def name(...), do: value - with a guard before the comma or not; the value must end on its line.
        if (FirstAtTheTop(tail, ", do:") is not { } keyword) return null;
        var value = tail[(keyword + ", do:".Length)..];
        var valueColumn = after + keyword + ", do:".Length + (value.Length - value.TrimStart().Length);
        value = value.Trim();
        if (value.Length == 0 || GoesOnAfter().IsMatch(value) || !RuleText.Balanced(value)) return null;

        return new Clause(kind, name.Value, arity, index + 1, name.Index, index + 1, (value, valueColumn));
    }

    /// <summary>The places a clause gives something back that can be read: where it ends, and where each branch it ends with ends.</summary>
    private List<GivenBack> PlacesOf(Clause clause, IReadOnlyList<string> masked)
    {
        var places = new List<GivenBack>();

        if (clause.OneLineValue is var (text, column))
        {
            AddExpression(places, clause.Header, column, text);
            return places;
        }

        // A def can go on with rescue, catch and after, which leave what its body gives as it is - but not with else, which matches it.
        var bodyEnd = clause.End - 1;
        for (var line = clause.Header + 1; line < clause.End; line++)
        {
            if (DepthWithin(masked, clause.Header + 1, line) != 0 || PartOfADef().Match(masked[line - 1]) is not { Success: true } part) continue;
            if (part.Groups["part"].Value == "else") return places;
            bodyEnd = line - 1;
            break;
        }

        AddLastExpression(places, masked, clause.Header + 1, bodyEnd);
        return places;
    }

    /// <summary>The places the last expression of the lines from first to last gives something back.</summary>
    private void AddLastExpression(List<GivenBack> places, IReadOnlyList<string> masked, int first, int last)
    {
        var end = Enumerable.Range(first, Math.Max(0, last - first + 1)).LastOrDefault(line => masked[line - 1].Trim().Length > 0);
        if (end == 0) return;

        var text = masked[end - 1];
        var code = text.Trim();
        var column = text.Length - text.TrimStart().Length;

        if (code == "end")
        {
            if (OpeningOf(masked, first, end) is not { } opening || GoesOnAfter().IsMatch(PreviousCode(masked, first, opening))) return;

            if (IfOrUnless().IsMatch(masked[opening - 1])) AddBranches(places, masked, opening, end);
            else if (CaseOrCond().IsMatch(masked[opening - 1])) AddClauses(places, masked, opening, end);
            return;
        }

        // An expression that goes on from the line above ends here, but is more than this line: a value, never nil alone.
        if (GoesOnFromAbove().IsMatch(text) || GoesOnAfter().IsMatch(PreviousCode(masked, first, end)) || Dialect.BlocksOpened(text) != 0)
        {
            places.Add(new GivenBack(end, column, null, null));
            return;
        }

        AddExpression(places, end, column, code);
    }

    /// <summary>The branches of an if or unless that ends a body: the last expression before its else, and after it.</summary>
    private void AddBranches(List<GivenBack> places, IReadOnlyList<string> masked, int opening, int end)
    {
        var elseLine = Enumerable.Range(opening + 1, Math.Max(0, end - opening - 1))
            .FirstOrDefault(line => DepthWithin(masked, opening + 1, line) == 0 && ElseAlone().IsMatch(masked[line - 1]));

        AddLastExpression(places, masked, opening + 1, elseLine > 0 ? elseLine - 1 : end - 1);
        if (elseLine > 0) AddLastExpression(places, masked, elseLine + 1, end - 1);
    }

    /// <summary>The clauses of a case or cond that ends a body, pattern -&gt; value: each one's last expression.</summary>
    private void AddClauses(List<GivenBack> places, IReadOnlyList<string> masked, int opening, int end)
    {
        var starts = Enumerable.Range(opening + 1, Math.Max(0, end - opening - 1))
            .Where(line => DepthWithin(masked, opening + 1, line) == 0 && ArrowAtTheTop(masked[line - 1]) is not null)
            .ToList();

        for (var each = 0; each < starts.Count; each++)
        {
            var line = starts[each];
            var lastOfIt = each + 1 < starts.Count ? starts[each + 1] - 1 : end - 1;
            var text = masked[line - 1];
            var arrow = ArrowAtTheTop(text)!.Value;
            var afterArrow = text[(arrow + 2)..];

            if (afterArrow.Trim().Length == 0)
            {
                AddLastExpression(places, masked, line + 1, lastOfIt);
                continue;
            }

            if (Dialect.BlocksOpened(text) != 0) continue;

            var moreLines = Enumerable.Range(line + 1, Math.Max(0, lastOfIt - line)).Any(below => masked[below - 1].Trim().Length > 0);
            if (moreLines) AddLastExpression(places, masked, line + 1, lastOfIt);
            else AddExpression(places, line, arrow + 2 + (afterArrow.Length - afterArrow.TrimStart().Length), afterArrow.Trim());
        }
    }

    /// <summary>An expression on one line: nil, an if written with its keywords whose branches are read in turn, or a value.</summary>
    private void AddExpression(List<GivenBack> places, int line, int column, string code)
    {
        if (code == "nil")
        {
            places.Add(new GivenBack(line, column, null, "nil"));
            return;
        }

        if (KeywordIf().Match(code) is { Success: true } keywordIf)
        {
            var arguments = code[keywordIf.Length..];
            var argumentsColumn = column + keywordIf.Length;
            if (code[keywordIf.Length - 1] == '(')
            {
                if (Brackets.ClosingParenthesis(code, keywordIf.Length - 1) != code.Length - 1) return;
                arguments = arguments[..^1];
            }

            // An if with no else gives nil when its condition does not hold, with no nil written: what it gives is not said.
            if (FirstAtTheTop(arguments, ", do:") is not { } doAt || FirstAtTheTop(arguments, ", else:") is not { } elseAt || elseAt < doAt) return;

            AddKeywordValue(places, line, argumentsColumn, arguments, doAt + ", do:".Length, elseAt);
            AddKeywordValue(places, line, argumentsColumn, arguments, elseAt + ", else:".Length, arguments.Length);
            return;
        }

        // name = value gives back the value, which is not read further.
        if (Binds().IsMatch(code)) return;

        places.Add(new GivenBack(line, column, null, null));
    }

    private void AddKeywordValue(List<GivenBack> places, int line, int argumentsColumn, string arguments, int from, int to)
    {
        var value = arguments[from..to];
        AddExpression(places, line, argumentsColumn + from + (value.Length - value.TrimStart().Length), value.Trim());
    }

    /// <summary>The line the block that ends on a line opened on: counted back from it, each do and fn opening one and each end closing one.</summary>
    private int? OpeningOf(IReadOnlyList<string> masked, int first, int end)
    {
        var depth = 0;
        for (var line = end; line >= first; line--)
        {
            depth += Dialect.BlocksOpened(masked[line - 1]);
            if (depth == 0) return line;
        }

        return null;
    }

    /// <summary>How many blocks opened from the first line are still open as a line begins.</summary>
    private int DepthWithin(IReadOnlyList<string> masked, int first, int line) =>
        Enumerable.Range(first, Math.Max(0, line - first)).Sum(above => Dialect.BlocksOpened(masked[above - 1]));

    /// <summary>The code of the last line with any between the first line and the one given, or "".</summary>
    private static string PreviousCode(IReadOnlyList<string> masked, int first, int line) =>
        Enumerable.Range(first, Math.Max(0, line - first)).Select(above => masked[above - 1]).LastOrDefault(text => text.Trim().Length > 0) ?? "";

    private static int? NextCodeLine(IReadOnlyList<string> masked, int from) =>
        Enumerable.Range(from, Math.Max(0, masked.Count - from)).Cast<int?>().FirstOrDefault(index => masked[index!.Value].Trim().Length > 0);

    /// <summary>Where a clause's arrow is on its line: one outside any brackets with no fn before it - or null.</summary>
    private static int? ArrowAtTheTop(string masked) =>
        FirstAtTheTop(masked, "->") is { } arrow && !Regex.IsMatch(masked[..arrow], @"(?<![\w.:])fn\b") ? arrow : null;

    /// <summary>Where the first of these words is, outside any brackets - or null.</summary>
    private static int? FirstAtTheTop(string masked, string words) =>
        OutsideBrackets(masked).Where(index => string.CompareOrdinal(masked, index, words, 0, words.Length) == 0).Cast<int?>().FirstOrDefault();

    /// <summary>
    /// Every place of the text outside its brackets - &lt;&lt; and &gt;&gt; are a pair of them, around a binary's parts, which
    /// commas separate as they do parameters. A letter written after a ?, as ?( and ?, are, is no bracket and no comma.
    /// </summary>
    private static IEnumerable<int> OutsideBrackets(string masked)
    {
        var depth = 0;
        for (var index = 0; index < masked.Length; index++)
        {
            var letter = masked[index];
            if (letter == '?' && (index == 0 || !char.IsLetterOrDigit(masked[index - 1]) && masked[index - 1] != '_')) index++;
            else if (letter is '(' or '[' or '{') depth++;
            else if (letter is ')' or ']' or '}') depth--;
            else if (letter is '<' or '>' && IsTwice(masked, index))
            {
                depth += letter == '<' ? 1 : -1;
                index++;
            }
            else if (depth == 0) yield return index;
        }
    }

    /// <summary>Whether a letter is there twice and no more: &lt;&lt; opens a binary, and &lt;&lt;&lt; is an operator.</summary>
    private static bool IsTwice(string masked, int index) =>
        index + 1 < masked.Length && masked[index + 1] == masked[index] && (index + 2 == masked.Length || masked[index + 2] != masked[index]);
}
