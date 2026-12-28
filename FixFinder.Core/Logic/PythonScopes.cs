using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using FixFinder.Core.LocalFixes;

namespace FixFinder.Core.Logic;

/// <summary>
/// What Python's indentation says of a masked line: the function or class it is in, where its statement ends, whether a block
/// always leaves its function, and whether two lines can both run - so a check claims only what the code round a line shows.
/// </summary>
internal static partial class PythonScopes
{
    [GeneratedRegex(@"^\s*(?:(?:async\s+)?(?:def|for|with)|class|if|elif|else|while|try|except|finally|match|case)\b")]
    private static partial Regex OpensABlock();

    [GeneratedRegex(@"^\s*(?:async\s+)?def\b")]
    private static partial Regex OpensAFunction();

    /// <summary>A block a line is in: its header, and the lines of its body.</summary>
    internal readonly record struct Block(int Header, int First, int End);

    /// <summary>The headers of the blocks round a line, nearest first: the if, the for, the def, the class.</summary>
    public static IEnumerable<int> HeadersAround(IReadOnlyList<string> masked, int line)
    {
        var headers = HeadersRead.GetValue(masked, HeaderOfEachLine);
        for (var header = headers[line]; header != None; header = headers[header]) yield return header;
    }

    private const int None = -1;

    /// <summary>Each line's closest header, worked out once for all of a file's lines and kept while the lines are.</summary>
    private static readonly ConditionalWeakTable<IReadOnlyList<string>, int[]> HeadersRead = new();

    private static int[] HeaderOfEachLine(IReadOnlyList<string> masked)
    {
        var headers = new int[masked.Count];

        // The headers so far that a line below could still be in the block of, each indented more than the one before it.
        var open = new List<(int Line, int Width)>();
        for (var line = 0; line < masked.Count; line++)
        {
            var width = PythonBlocks.Indent(masked[line]).Length;
            var closest = open.Count - 1;
            while (closest >= 0 && open[closest].Width >= width) closest--;
            headers[line] = closest < 0 ? None : open[closest].Line;

            if (!OpensABlock().IsMatch(masked[line])) continue;
            open.RemoveRange(closest + 1, open.Count - closest - 1);
            open.Add((line, width));
        }

        return headers;
    }

    private static Block BlockOf(IReadOnlyList<string> masked, int header)
    {
        var (first, end) = PythonBlocks.Body(masked, header);
        return new Block(header, first, end);
    }

    /// <summary>The function a line is in, or null for one that runs with the file or as its class is made.</summary>
    public static Block? FunctionAround(IReadOnlyList<string> masked, int line)
    {
        foreach (var header in HeadersAround(masked, line))
            if (OpensAFunction().IsMatch(masked[header])) return BlockOf(masked, header);
        return null;
    }

    /// <summary>Whether a line is written straight in a class - what it gives a value is the class's, not a variable.</summary>
    public static bool IsInAClassItself(IReadOnlyList<string> masked, int line)
    {
        foreach (var header in HeadersAround(masked, line))
        {
            if (OpensAFunction().IsMatch(masked[header])) return false;
            if (masked[header].TrimStart().StartsWith("class", StringComparison.Ordinal)) return true;
        }

        return false;
    }

    /// <summary>The last line of the statement a line is in: past what its brackets leave open, and a \ at its end.</summary>
    public static int EndOfStatement(IReadOnlyList<string> masked, int[] open, int line)
    {
        while (line + 1 < masked.Count && (open[line + 1] != 0 || masked[line].TrimEnd().EndsWith('\\') ||
                                           CodeText.GoesOnWithAStatement(masked[line + 1].AsSpan().TrimStart()))) line++;
        return line;
    }

    /// <summary>
    /// The name of the call whose brackets a place in a line is straight inside - print, self.write, ValueError - or "" for a
    /// list's, a dictionary's or plain brackets; null outside any.
    /// </summary>
    public static string? CallAround(IReadOnlyList<string> masked, int[] open, int line, int column)
    {
        var closed = 0;
        for (var at = line; at >= 0; at--)
        {
            var code = at == line ? masked[at][..column] : masked[at];
            for (var character = code.Length - 1; character >= 0; character--)
            {
                if (code[character] is ')' or ']' or '}') closed++;
                else if (code[character] is '(' or '[' or '{' && closed-- == 0)
                    return code[character] == '(' ? Regex.Match(code[..character], @"[\w.]*$").Value : "";
            }

            if (open[at] == 0) return null;
        }

        return null;
    }

    /// <summary>
    /// Whether a block always leaves its function, or never ends: its last statement is a return, a raise or an exit, a choice
    /// every way of which is, or a loop without an end. One not sure to - a loop, a match - is said not to; a call that never
    /// comes back is not known to.
    /// </summary>
    public static bool AlwaysLeaves(IReadOnlyList<string> masked, int[] open, int first, int end)
    {
        var statements = PythonBlocks.Statements(masked, first, end).Where(line => open[line] == 0).ToList();
        if (statements.Count == 0) return false;

        var indent = PythonBlocks.Indent(masked[statements[0]]).Length;
        var own = statements.Where(line => PythonBlocks.Indent(masked[line]).Length == indent).ToList();
        for (var at = 0; at < own.Count; at++)
        {
            var text = masked[own[at]].TrimStart();
            if (Leaves().IsMatch(text)) return true;
            if (Regex.IsMatch(text, @"^while\s+(?:True|1)\s*:") && !BreaksOut(masked, BlockOf(masked, own[at]))) return true;
            if (Regex.IsMatch(text, @"^(?:async\s+)?with\b") && BranchLeaves(own[at])) return true;

            if (Regex.IsMatch(text, @"^if\b"))
            {
                List<int> branches = [own[at], .. own.Skip(at + 1).TakeWhile(line => Regex.IsMatch(masked[line], @"^\s*(?:elif|else)\b"))];
                if (Regex.IsMatch(masked[branches[^1]], @"^\s*else\b") && branches.All(BranchLeaves)) return true;
            }
            else if (Regex.IsMatch(text, @"^try\b"))
            {
                List<int> ways = [.. own.Skip(at + 1).TakeWhile(line => Regex.IsMatch(masked[line], @"^\s*(?:except|else|finally)\b"))];
                int? Way(string word) => ways.Where(line => Regex.IsMatch(masked[line], $@"^\s*{word}\b")).Select(line => (int?)line).FirstOrDefault();
                if (Way("finally") is { } last && BranchLeaves(last)) return true;
                var withoutAMistake = BranchLeaves(own[at]) || (Way("else") is { } otherwise && BranchLeaves(otherwise));
                if (withoutAMistake && ways.Where(line => Regex.IsMatch(masked[line], @"^\s*except\b")).All(BranchLeaves)) return true;
            }
        }

        return false;

        bool BranchLeaves(int header)
        {
            // What follows the colon on the header's own line - if done: return.
            var (bodyFirst, bodyEnd) = PythonBlocks.Body(masked, header);
            return Regex.IsMatch(masked[header], @":\s*(?:return|raise)\b") || AlwaysLeaves(masked, open, bodyFirst, bodyEnd);
        }
    }

    [GeneratedRegex(@"^(?:return|raise)\b|^(?:sys\.|os\.)?_?(?:exit|quit|abort)\s*\(|^assert\s+(?:False|0)\b")]
    private static partial Regex Leaves();

    /// <summary>Whether a break leaves the loop itself - not one of a loop inside it.</summary>
    private static bool BreaksOut(IReadOnlyList<string> masked, Block loop) =>
        Enumerable.Range(loop.First, loop.End - loop.First).Any(line => Regex.IsMatch(masked[line], @"(?:^\s*|:\s*)break\b") &&
            HeadersAround(masked, line).First(header => Regex.IsMatch(masked[header], @"^\s*(?:(?:async\s+)?for|while)\b")) == loop.Header);

    /// <summary>
    /// Whether a later line can run after an earlier one has in the same pass: not in another branch of the same choice, and not
    /// past a block the earlier one is in that always leaves.
    /// </summary>
    public static bool CanBothRun(IReadOnlyList<string> masked, int[] open, int earlier, int later)
    {
        if (Leaves().IsMatch(masked[earlier].TrimStart()) && EndOfStatement(masked, open, earlier) < later) return false;

        foreach (var header in HeadersAround(masked, later))
        {
            if (header <= earlier) break;
            if (!Regex.IsMatch(masked[header], @"^\s*(?:elif|else)\b")) continue;
            var indent = PythonBlocks.Indent(masked[header]).Length;
            var start = Enumerable.Range(0, header).Reverse().FirstOrDefault(line => masked[line].Trim().Length > 0 && open[line] == 0 &&
                PythonBlocks.Indent(masked[line]).Length <= indent && !Regex.IsMatch(masked[line], @"^\s*elif\b"), 0);
            if (earlier > start && Regex.IsMatch(masked[start], @"^\s*if\b")) return false;
        }

        var within = earlier;
        foreach (var header in HeadersAround(masked, earlier))
        {
            var block = BlockOf(masked, header);
            if (later < block.End) return true;
            if (OpensAFunction().IsMatch(masked[header])) return false;
            if (AlwaysLeaves(masked, open, AfterWhatIsUnder(masked, within, block.End), block.End)) return false;
            within = header;
        }

        return true;
    }

    /// <summary>The first line after one, and after the block it heads, that is indented no more than it.</summary>
    private static int AfterWhatIsUnder(IReadOnlyList<string> masked, int line, int end)
    {
        var indent = PythonBlocks.Indent(masked[line]).Length;
        var after = line + 1;
        while (after < end && !CodeText.EndsBlock(masked[after], indent)) after++;
        return after;
    }

    /// <summary>
    /// Every name a line can read: those its function, and the functions round it, give a value or are handed, and those given
    /// one outside any function. A name only another function has is not among them.
    /// </summary>
    public static HashSet<string> NamesWithin(IReadOnlyList<string> masked, int line, HashSet<string> givenOutsideFunctions)
    {
        var names = new HashSet<string>(givenOutsideFunctions, StringComparer.Ordinal);
        foreach (var header in HeadersAround(masked, line).Where(header => OpensAFunction().IsMatch(masked[header])))
        {
            var (_, end) = PythonBlocks.Body(masked, header);
            names.UnionWith(PythonBlocks.DefinedNames([.. Enumerable.Range(header, end - header).Select(inside => masked[inside])]));
        }

        return names;
    }

    /// <summary>Where a name is given what it holds: the function it is a variable of, or -1 for the file's own; the lines that give it a value; and whether the function is handed it.</summary>
    internal sealed record Givens(int Function, IReadOnlyList<int> Lines, bool HandedIn)
    {
        /// <summary>Whether something in the code gives the name a value at all.</summary>
        public bool Any => HandedIn || Lines.Count > 0;
    }

    /// <summary>
    /// Where the name a line reads is given its value, looked for as Python looks for it: in the line's own function, then in
    /// each function round that one, then in the file outside every function. The same name in another function is another
    /// variable, and says nothing of this one.
    /// </summary>
    public static Givens WhereGiven(IReadOnlyList<string> masked, int line, string name)
    {
        var open = PythonBlocks.OpenBrackets(masked);
        foreach (var header in HeadersAround(masked, line).Where(header => OpensAFunction().IsMatch(masked[header])))
        {
            var signatureEnds = EndOfStatement(masked, open, header);
            var (_, end) = PythonBlocks.Body(masked, signatureEnds == header ? header : signatureEnds);
            var handedIn = WordLines.HoldingBetween(masked, name, header, signatureEnds + 1).Any(part => IsAParameter(masked[part], name));
            List<int> given = [.. WordLines.HoldingBetween(masked, name, signatureEnds + 1, end).Where(inside => FunctionOf(masked, inside) == header && Gives(masked[inside], name, open[inside]))];
            if (handedIn || given.Count > 0) return new Givens(header, given, handedIn);
        }

        return new Givens(None, [.. WordLines.Holding(masked, name).Where(outside => FunctionOf(masked, outside) == None && !IsInAClassItself(masked, outside) &&
                                                                                    Gives(masked[outside], name, open[outside]))], false);
    }

    /// <summary>
    /// Whether every line that gives the name a line reads its value gives it one this says it is - and there is one that does,
    /// and no function is handed it, which could be handed anything.
    /// </summary>
    public static bool IsOnlyGiven(IReadOnlyList<string> masked, int line, string name, Func<string, bool> isSuchAValue)
    {
        var givens = WhereGiven(masked, line, name);
        return !givens.HandedIn && givens.Lines.Count > 0 && givens.Lines.All(given => isSuchAValue(masked[given]));
    }

    /// <summary>The header of the class a method is written straight in, or -1 for a function that is in none.</summary>
    public static int ClassOf(IReadOnlyList<string> masked, int line)
    {
        foreach (var header in HeadersAround(masked, line))
        {
            if (OpensAFunction().IsMatch(masked[header])) return None;
            if (masked[header].TrimStart().StartsWith("class", StringComparison.Ordinal)) return header;
        }

        return None;
    }

    /// <summary>The header of the function a line is in, or -1 for one outside every function; a function's own header is outside it.</summary>
    public static int FunctionOf(IReadOnlyList<string> masked, int line)
    {
        foreach (var header in HeadersAround(masked, line))
            if (OpensAFunction().IsMatch(masked[header])) return header;
        return None;
    }

    private static bool IsAParameter(string signature, string name) =>
        Regex.IsMatch(Regex.Replace(signature, @"\bdef\s+\w+", "def"), $@"(?:[(,*]|^)\s*{Regex.Escape(name)}\s*(?:[:=,)]|$)");

    /// <summary>Whether a line gives a name a value in any of the ways Python has, or says it is another scope's; name=... in a call's brackets does not.</summary>
    private static bool Gives(string code, string name, int open)
    {
        var n = $@"(?<![\w.]){Regex.Escape(name)}(?!\w)";
        return open == 0 && Regex.Matches(code, $@"{n}\s*(?:,[^=]*?)?(?:[-+*/%@&|^]|//|\*\*|<<|>>)?=(?!=)|(?<=^\s*){n}\s*:[^=]*=(?!=)").Any(given => IsOutsideBrackets(code, given.Index)) ||
               Regex.IsMatch(code, $@"\bfor\b[^:]*?{n}[^:]*?\bin\b|\b(?:def|class|as)\s+{n}|\b(?:import|global|nonlocal)\b.*{n}|{n}\s*:=");
    }

    private static bool IsOutsideBrackets(string code, int column)
    {
        var depth = 0;
        foreach (var character in code.AsSpan(0, column)) depth += character is '(' or '[' or '{' ? 1 : character is ')' or ']' or '}' ? -1 : 0;
        return depth <= 0;
    }

    /// <summary>The names given a value outside any function or class: those every line of the file can read.</summary>
    public static HashSet<string> GivenOutsideFunctions(IReadOnlyList<string> masked)
    {
        var outside = new List<string>();
        for (var line = 0; line < masked.Count; line++)
        {
            outside.Add(masked[line]);
            if (!OpensAFunction().IsMatch(masked[line]) && !Regex.IsMatch(masked[line], @"^\s*class\b")) continue;

            // The function's name is given here; what it is handed, and what its body gives a value, are its own.
            outside[^1] = Regex.Replace(masked[line], @"\(.*$", "():");
            line = Math.Max(line, PythonBlocks.Body(masked, line).End - 1);
        }

        return PythonBlocks.DefinedNames(outside);
    }
}
