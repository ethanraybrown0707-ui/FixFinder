using System.Text.RegularExpressions;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Parsing.Parsers;

namespace FixFinder.Core.LocalFixes.Rules;

/// <summary>
/// The blocks of a script Bash could not read, followed a word at a time: what each opens with, whether its then or do came, and
/// what is left open at the end. The script has no tree while it cannot be read, so its lines are gone through with their text
/// and comments blanked.
/// </summary>
internal static partial class BashBlocks
{
    /// <summary>A block: the word it opens with, its line, from 0, and whether the then or do it needs has come.</summary>
    public sealed record Opened(string Word, int Line, bool Entered);

    /// <summary>What was found: the blocks never closed, and the if, elif, while, until or for whose then or do never came.</summary>
    public sealed record Followed(IReadOnlyList<Opened> NeverClosed, IReadOnlyList<Opened> NeverEntered);

    [GeneratedRegex(@"(?<![\w$./=""'-])(?:if|then|elif|else|fi|for|while|until|select|do|done|case|esac)(?![\w$./=""'-])|(?<![\w$])\{(?=\s|$)|(?<![\w$}])\}(?=[\s;&|)]|$)")]
    private static partial Regex Word();

    /// <summary>What a word that opens or closes a block can stand after: a line's start, the end of another command, or a word that begins commands.</summary>
    [GeneratedRegex(@"(?:^|[;&|({!`]|\b(?:then|do|else|if|elif|while|until|time)|\)|\besac|\bdone|\bfi)\s*$")]
    private static partial Regex CanStartACommand();

    [GeneratedRegex(@"^\s*(?:function\s+)?[\w.:-]+\s*(?:\(\s*\))?\s*$")]
    private static partial Regex FunctionName();

    public static Followed Follow(IReadOnlyList<string> masked)
    {
        var open = new Stack<Opened>();
        var neverEntered = new List<Opened>();
        var neverClosed = new List<Opened>();

        void Close(string opener)
        {
            // What was opened inside and never closed is left behind when what it is in closes.
            var given = opener.Split(' ');
            if (!open.Any(block => given.Contains(block.Word))) return;
            while (!given.Contains(open.Peek().Word)) neverClosed.Add(open.Pop());
            var closed = open.Pop();
            if (!closed.Entered) neverEntered.Add(closed);
        }

        for (var line = 0; line < masked.Count; line++)
        {
            foreach (Match word in Word().Matches(masked[line]))
            {
                var before = masked[line][..word.Index];
                var startsACommand = CanStartACommand().IsMatch(before) || word.Value == "{" && FunctionName().IsMatch(before);

                // for x in and case x in come before their do; done, fi and esac can follow what ended the line above.
                if (!startsACommand) continue;

                switch (word.Value)
                {
                    case "if" or "while" or "until" or "for" or "select":
                        open.Push(new Opened(word.Value, line, Entered: false));
                        break;
                    case "case" or "{":
                        open.Push(new Opened(word.Value, line, Entered: true));
                        break;
                    case "then" when open.Count > 0 && open.Peek().Word == "if":
                    case "do" when open.Count > 0 && open.Peek().Word is "while" or "until" or "for" or "select":
                        open.Push(open.Pop() with { Entered = true });
                        break;
                    case "elif" when open.Count > 0 && open.Peek().Word == "if":
                    {
                        // Each elif needs a then of its own.
                        var above = open.Pop();
                        if (!above.Entered) neverEntered.Add(above);
                        open.Push(new Opened("if", line, Entered: false));
                        break;
                    }

                    case "else" when open.Count > 0 && open.Peek() is { Word: "if", Entered: false } withoutThen:
                        neverEntered.Add(open.Pop());
                        open.Push(withoutThen with { Entered = true });
                        break;
                    case "fi":
                        Close("if");
                        break;
                    case "done":
                        Close("while until for select");
                        break;
                    case "esac":
                        Close("case");
                        break;
                    case "}":
                        Close("{");
                        break;
                }
            }
        }

        neverClosed.AddRange(open);
        return new Followed([.. neverClosed.OrderBy(block => block.Line)], [.. neverEntered.OrderBy(block => block.Line)]);
    }

    public static string CloserOf(string opener) => opener switch { "if" => "fi", "case" => "esac", "{" => "}", _ => "done" };

    /// <summary>The script a syntax error is in, with its text and comments blanked; null for any other error.</summary>
    public static (SourceFile Source, IReadOnlyList<string> Masked, int Line, string Message)? Refused(LocalFixContext context)
    {
        if (context.Error is not { LanguageId: "bash", ExceptionType: BashParser.SyntaxError, Message: { } message } || context.Frame is not { Line: { } line } frame) return null;
        return context.Read(frame.File) is { } source && Execution.BashPrograms.IsBash(source.Path)
            ? (source, CodeText.MaskAll(source.Lines, Syntax.Bash), Math.Clamp(line, 1, Math.Max(1, source.Count)), message)
            : null;
    }

    /// <summary>Whether the script can be read once a change is made in it.</summary>
    public static bool ReadsWith(SourceFile source, LocalFix fix) => fix.ApplyTo(source) is { } changed && BashScript.Read(string.Join('\n', changed)) is not null;
}

/// <summary>An if or elif with no then, or a loop with no do, so Bash read the lines below as more of its question. The word goes at the line's end.</summary>
public sealed partial class BashMissingThenOrDo : ILocalFixRule
{
    public string Id => "bash-missing-then-or-do";

    [GeneratedRegex(@"(?:\\|&&|\|\||\|)\s*$")]
    private static partial Regex GoesOn();

    public LocalFix? Propose(LocalFixContext context)
    {
        if (BashBlocks.Refused(context) is not var (source, masked, _, message) || !message.StartsWith("syntax error near unexpected token", StringComparison.Ordinal)) return null;
        if (BashBlocks.Follow(masked).NeverEntered is not [var block, ..] || GoesOn().IsMatch(masked[block.Line])) return null;

        var (word, needs) = block.Word == "if" ? (masked[block.Line].Contains("elif", StringComparison.Ordinal) ? "elif" : "if", "then") : (block.Word, "do");
        var (code, comment) = CodeText.SplitComment(source.Lines[block.Line], Syntax.Bash);
        var fix = LocalFix.ReplaceLine(Id, $"Put {needs} after the {word} on line {block.Line + 1}",
            $"In Bash, what {(needs == "then" ? $"an {word} asks" : $"a {word} goes round")} ends with the word {needs}, after a ; or on the next line. Without it, Bash took the " +
            "lines below for more of it, and stopped where they could not be.",
            source.Path, block.Line + 1, code.TrimEnd().TrimEnd(';') + $"; {needs}" + comment);
        return BashBlocks.ReadsWith(source, fix) ? fix : null;
    }
}

/// <summary>
/// "unexpected end of file from `if' command on line 3": a block is never closed. The word that closes it goes where its
/// indentation ends.
/// </summary>
public sealed class BashMissingEnd : ILocalFixRule
{
    public string Id => "bash-missing-end";

    public LocalFix? Propose(LocalFixContext context)
    {
        if (BashBlocks.Refused(context) is not var (source, masked, _, message) || !message.StartsWith("syntax error: unexpected end of file", StringComparison.Ordinal)) return null;
        if (BashBlocks.Follow(masked).NeverClosed is not [var block] || BashElseIf.Written().IsMatch(string.Join('\n', masked))) return null;

        var closer = BashBlocks.CloserOf(block.Word);
        var named = block.Word == "{" ? "block" : block.Word;
        var fix = LocalFix.Insert(Id, $"Close the {named} on line {block.Line + 1} with {closer}",
            $"The {named} on line {block.Line + 1} is closed by {closer}, and none was found for it, so Bash reached the end of the file inside it. It goes where its indentation ends - " +
            "after the last line indented inside it.",
            source.Path, LeftOpen.BlockEndsBefore(source.Lines, masked, block.Line), [CodeText.Indentation(source.Lines[block.Line]) + closer]);
        return BashBlocks.ReadsWith(source, fix) ? fix : null;
    }
}

/// <summary><c>else if</c>: Bash writes elif, and else if opens an if of its own, which needs a fi of its own.</summary>
public sealed partial class BashElseIf : ILocalFixRule
{
    public string Id => "bash-elif";

    [GeneratedRegex(@"(?<=^|[;\s])else[ \t]+if(?=\s)", RegexOptions.Multiline)]
    internal static partial Regex Written();

    public LocalFix? Propose(LocalFixContext context)
    {
        if (BashBlocks.Refused(context) is not var (source, masked, _, message) || !message.StartsWith("syntax error: unexpected end of file", StringComparison.Ordinal)) return null;

        var lines = Enumerable.Range(0, masked.Count).Where(index => Written().IsMatch(masked[index])).ToList();
        if (lines.Count == 0) return null;

        var (first, last) = (lines[0], lines[^1]);
        var fix = new LocalFix
        {
            RuleId = Id, Title = "Write elif",
            Explanation = "Bash writes \"else if\" as one word, elif. else if is an else with a new if inside it, which needs a fi of its own, so Bash reached the end of the file " +
                          "still looking for one.",
            File = source.Path, StartLine = first + 1, RemoveCount = last - first + 1,
            NewLines =
            [
                .. Enumerable.Range(first, last - first + 1).Select(index => Written().Match(masked[index]) is { Success: true } written
                    ? source.Lines[index][..written.Index] + "elif" + source.Lines[index][(written.Index + written.Length)..]
                    : source.Lines[index]),
            ],
        };
        return BashBlocks.ReadsWith(source, fix) ? fix : null;
    }
}

/// <summary>
/// <c>if (mark &gt; 50) {</c>, and while and for written so, as C, Java and JavaScript write them. In Bash ( ) runs a command, (( )) asks
/// about numbers, and the block is then ... fi or do ... done.
/// </summary>
public sealed partial class BashBracesForBlocks : ILocalFixRule
{
    public string Id => "bash-braces-for-blocks";

    [GeneratedRegex(@"^(?<indent>\s*)(?<word>if|while|for)\s*\((?<asked>.*)\)\s*\{\s*$")]
    private static partial Regex Opens();

    [GeneratedRegex(@"^\s*\}\s*(?:(?<else>else)(?:\s+if\s*\((?<asked>.*)\))?\s*\{)?\s*$")]
    private static partial Regex Closes();

    /// <summary>What (( )) can ask: numbers, variables, comparisons and sums, and nothing that is text.</summary>
    [GeneratedRegex(@"^[\w\s$<>=!&|+\-*/%();]+$")]
    private static partial Regex AboutNumbers();

    public LocalFix? Propose(LocalFixContext context)
    {
        if (BashBlocks.Refused(context) is not var (source, masked, line, _) || Opens().Match(masked[line - 1]) is not { Success: true } opens) return null;

        var word = opens.Groups["word"].Value;
        var asked = WithoutBracketsRoundIt(source.Lines[line - 1].Substring(opens.Groups["asked"].Index, opens.Groups["asked"].Length));
        if (!AboutNumbers().IsMatch(asked) || (word == "for") != (asked.Count(letter => letter == ';') == 2)) return null;

        var indent = opens.Groups["indent"].Value;
        var (enters, ends) = word == "if" ? ("then", "fi") : ("do", "done");
        var lines = new List<string> { $"{indent}{word} (( {asked} )); {enters}" };

        for (var index = line; index < source.Count; index++)
        {
            if (CodeText.Indentation(masked[index]) != indent || Closes().Match(masked[index]) is not { Success: true } closes)
            {
                lines.Add(source.Lines[index]);
                continue;
            }

            if (closes.Groups["asked"].Success)
            {
                var next = WithoutBracketsRoundIt(source.Lines[index].Substring(closes.Groups["asked"].Index, closes.Groups["asked"].Length));
                if (word != "if" || !AboutNumbers().IsMatch(next)) return null;
                lines.Add($"{indent}elif (( {next} )); then");
                continue;
            }

            if (closes.Groups["else"].Success)
            {
                if (word != "if") return null;
                lines.Add($"{indent}else");
                continue;
            }

            lines.Add($"{indent}{ends}");
            return new LocalFix
            {
                RuleId = Id, Title = $"Write {word} (( {asked} )); {enters} ... {ends}",
                Explanation = $"This is how C, Java and JavaScript write it. In Bash, ( ) runs a command: what asks about numbers is (( )). And a block has no {{ }} - " +
                              $"{(word == "if" ? "an if's" : $"a {word}'s")} begins with {enters} and ends with {ends}.",
                File = source.Path, StartLine = line, RemoveCount = index - line + 2, NewLines = lines,
            };
        }

        return null;
    }

    /// <summary>What an if asks, without a second pair of brackets round all of it: (( mark > 50 )) has two already.</summary>
    private static string WithoutBracketsRoundIt(string asked)
    {
        asked = asked.Trim();
        if (asked.Length < 2 || asked[0] != '(' || asked[^1] != ')') return asked;

        var depth = 0;
        for (var at = 0; at < asked.Length - 1; at++)
        {
            depth += asked[at] switch { '(' => 1, ')' => -1, _ => 0 };
            if (depth == 0) return asked;
        }

        return asked[1..^1].Trim();
    }
}

/// <summary>
/// A block with nothing in it: "near unexpected token `}'", or fi, done, else or elif, straight after the line that opens the block.
/// : is the command that does nothing.
/// </summary>
public sealed partial class BashEmptyBlock : ILocalFixRule
{
    public string Id => "bash-empty-block";

    [GeneratedRegex(@"(?:(?<![\w$])\{|\b(?:then|do|else))\s*$")]
    private static partial Regex OpensABlock();

    [GeneratedRegex(@"^\s*(?:\}|(?:fi|done|else|elif)\b)")]
    private static partial Regex ClosesOne();

    public LocalFix? Propose(LocalFixContext context)
    {
        if (BashBlocks.Refused(context) is not var (source, masked, line, _) || !ClosesOne().IsMatch(masked[line - 1])) return null;

        var opener = Enumerable.Range(0, line - 1).LastOrDefault(index => masked[index].Trim().Length > 0, -1);
        if (opener < 0 || !OpensABlock().IsMatch(masked[opener])) return null;

        var fix = LocalFix.Insert(Id, "Put : in the block, which does nothing",
            $"Bash does not allow a block with no command in it, and a comment is none. The block line {opener + 1} opens has nothing before line {line} ends it. : is a command that does nothing, and holds its " +
            "place until there is one to write.",
            source.Path, line, [CodeText.Indentation(source.Lines[line - 1]) + "  :"]);
        return BashBlocks.ReadsWith(source, fix) ? fix : null;
    }
}

/// <summary>"near unexpected token `)'" in a case: the choice above has no ;; to end it.</summary>
public sealed class BashChoiceNotEnded : ILocalFixRule
{
    public string Id => "bash-choice-not-ended";

    public LocalFix? Propose(LocalFixContext context)
    {
        if (BashBlocks.Refused(context) is not var (source, masked, line, message) || message != "syntax error near unexpected token `)'") return null;

        var above = Enumerable.Range(0, line - 1).LastOrDefault(index => masked[index].Trim().Length > 0, -1);
        if (above < 0 || masked[above].TrimEnd().EndsWith(";;", StringComparison.Ordinal)) return null;

        var (code, comment) = CodeText.SplitComment(source.Lines[above], Syntax.Bash);
        var fix = LocalFix.ReplaceLine(Id, $"End line {above + 1} with ;;",
            "Each choice of a case ends with ;;. Without it, Bash took the next choice's pattern for more of the commands before it, and stopped at its ).",
            source.Path, above + 1, code.TrimEnd().TrimEnd(';').TrimEnd() + " ;;" + (comment.Length > 0 ? " " + comment.TrimStart() : ""));
        return BashBlocks.ReadsWith(source, fix) ? fix : null;
    }
}

/// <summary><c>do;</c>, <c>then;</c> and <c>{;</c>: a command comes after each, with no ; between.</summary>
public sealed partial class BashMarkAfterOpening : ILocalFixRule
{
    public string Id => "bash-mark-after-opening";

    [GeneratedRegex(@"(?<word>(?<![\w$])\{|\b(?:then|do|else))(?<mark>\s*;)(?!;)")]
    private static partial Regex Marked();

    public LocalFix? Propose(LocalFixContext context)
    {
        if (BashBlocks.Refused(context) is not var (source, masked, line, message) || message != "syntax error near unexpected token `;'") return null;
        if (Marked().Match(masked[line - 1]) is not { Success: true } marked) return null;

        var (word, mark) = (marked.Groups["word"].Value, marked.Groups["mark"]);
        var fix = LocalFix.ReplaceLine(Id, $"Take out the ; after {word}",
            $"A ; ends a command, and {word} is none: it begins the block, and the block's first command comes after it.",
            source.Path, line, source.Lines[line - 1].Remove(mark.Index, mark.Length));
        return BashBlocks.ReadsWith(source, fix) ? fix : null;
    }
}

/// <summary><c>if [[ $mark -gt 50 ]; then</c>: what [[ opens, ]] closes.</summary>
public sealed partial class BashDoubleBracketClosed : ILocalFixRule
{
    public string Id => "bash-double-bracket-closed";

    [GeneratedRegex(@"(?<!\])\](?!\])(?=\s*(?:;|&&|\|\||$))")]
    private static partial Regex OneBracket();

    public LocalFix? Propose(LocalFixContext context)
    {
        if (BashBlocks.Refused(context) is not var (source, masked, line, message) || !message.StartsWith("syntax error in conditional expression", StringComparison.Ordinal)) return null;
        if (masked[line - 1].IndexOf("[[", StringComparison.Ordinal) is var opened && opened < 0 || OneBracket().Match(masked[line - 1], opened) is not { Success: true } one) return null;

        var fix = LocalFix.ReplaceLine(Id, "Close [[ with ]]",
            "[[ is closed by ]], and this one has a single ], which Bash took for part of the question.",
            source.Path, line, source.Lines[line - 1].Insert(one.Index, "]"));
        return BashBlocks.ReadsWith(source, fix) ? fix : null;
    }
}

/// <summary><c>if[ $mark -gt 50 ]</c>: without a space, if[ is the name of a command, and no if at all.</summary>
public sealed partial class BashSpaceAfterIf : ILocalFixRule
{
    public string Id => "bash-space-after-if";

    [GeneratedRegex(@"^(?<before>\s*(?:if|elif|while|until))(?=\[|\(\()")]
    private static partial Regex Joined();

    public LocalFix? Propose(LocalFixContext context)
    {
        if (BashBlocks.Refused(context) is not var (source, masked, line, _) || Joined().Match(masked[line - 1]) is not { Success: true } joined) return null;

        var word = joined.Value.Trim();
        var fix = LocalFix.ReplaceLine(Id, $"Put a space after {word}",
            $"Bash tells words apart by the spaces between them, so {word}[ was the name of a command to it, and no {word}: the then or do after it belonged to nothing.",
            source.Path, line, source.Lines[line - 1].Insert(joined.Length, " "));
        return BashBlocks.ReadsWith(source, fix) ? fix : null;
    }
}

/// <summary>
/// <c>greet(name) {</c>: a Bash function's brackets are always empty. What it is called with is $1, $2 and on, which the names are
/// given on a line of their own. And <c>def greet() {</c>: the word other languages begin one with is left out.
/// </summary>
public sealed partial class BashFunctionParameters : ILocalFixRule
{
    public string Id => "bash-function-parameters";

    [GeneratedRegex(@"^(?<indent>\s*)(?:(?<word>def|func|fn|fun|function)\s+)?(?<name>[\w-]+)\s*\(\s*(?<names>\$?[A-Za-z_]\w*(?:\s*,\s*\$?[A-Za-z_]\w*)*)?\s*\)\s*\{\s*$")]
    private static partial Regex Header();

    public LocalFix? Propose(LocalFixContext context)
    {
        if (BashBlocks.Refused(context) is not var (source, masked, line, _) || Header().Match(masked[line - 1]) is not { Success: true } header) return null;

        var another = header.Groups["word"].Value is { Length: > 0 } word && word != "function" ? word : null;
        var before = $"{header.Groups["indent"].Value}{(another is null && header.Groups["word"].Success ? "function " : "")}{header.Groups["name"].Value}";
        var names = header.Groups["names"].Value.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(name => name.Trim().TrimStart('$')).ToList();
        if (names.Count > 9 || names.Count == 0 && another is null) return null;

        if (names.Count == 0)
        {
            var without = LocalFix.ReplaceLine(Id, $"Leave out {another}",
                $"A function in Bash is its name, ( ) and then its block, with no word before it. Bash took {another} for a command, and a ( cannot come after what a command is given.",
                source.Path, line, $"{before}() {{");
            return BashBlocks.ReadsWith(source, without) ? without : null;
        }

        var inside = Enumerable.Range(line, Math.Max(0, source.Count - line)).Select(index => source.Lines[index]).FirstOrDefault(text => text.Trim().Length > 0);
        var indent = inside is not null && CodeText.Indentation(inside).Length > CodeText.Indentation(source.Lines[line - 1]).Length
            ? CodeText.Indentation(inside)
            : CodeText.Indentation(source.Lines[line - 1]) + "  ";
        var given = string.Join(" ", names.Select((name, index) => $"{name}=${index + 1}"));

        var fix = new LocalFix
        {
            RuleId = Id, Title = $"{(another is null ? "Leave" : $"Leave out {another}, leave")} the brackets empty, and give {string.Join(" and ", names)} {(names.Count == 1 ? "its value" : "their values")} inside",
            Explanation = $"The brackets after a function's name are always empty in Bash. What it is called with - {header.Groups["name"].Value} {string.Join(" ", names)} - is $1, $2 and on " +
                          "inside it, in order, and local gives each a name that lasts while the function runs.",
            File = source.Path, StartLine = line, RemoveCount = 1, NewLines = [$"{before}() {{", $"{indent}local {given}"],
        };
        return BashBlocks.ReadsWith(source, fix) ? fix : null;
    }
}

/// <summary><c>total=$(add(2, 3))</c>, <c>greet("Ada")</c>: a Bash function is called as a command is, by its name and then what it is given, with spaces between.</summary>
public sealed partial class BashCallWithBrackets : ILocalFixRule
{
    public string Id => "bash-call-with-brackets";

    [GeneratedRegex(@"^\s*(?:function\s+(?<name>[\w-]+)|(?<name>[\w-]+)\s*\(\s*\))", RegexOptions.Multiline)]
    private static partial Regex Made();

    public LocalFix? Propose(LocalFixContext context)
    {
        if (BashBlocks.Refused(context) is not var (source, masked, line, _)) return null;

        var functions = Made().Matches(string.Join('\n', masked)).Select(made => made.Groups["name"].Value).Distinct(StringComparer.Ordinal);
        foreach (var name in functions)
        {
            var called = new Regex($@"(?<![\w$.-]){Regex.Escape(name)}\((?<given>[^()]+)\)").Match(masked[line - 1]);
            if (!called.Success) continue;

            var text = source.Lines[line - 1];
            var given = called.Groups["given"];
            var pieces = new List<string>();
            var from = given.Index;
            for (var at = given.Index; at <= given.Index + given.Length; at++)
            {
                if (at < given.Index + given.Length && masked[line - 1][at] != ',') continue;
                pieces.Add(text[from..at].Trim());
                from = at + 1;
            }

            var fix = LocalFix.ReplaceLine(Id, $"Call it as {name} {string.Join(" ", pieces)}",
                $"A function in Bash is called as any command is: its name, then what it is given, with spaces between and no brackets or commas. A ( after the name starts making a function.",
                source.Path, line, text[..called.Index] + $"{name} {string.Join(" ", pieces)}" + text[(called.Index + called.Length)..]);
            if (BashBlocks.ReadsWith(source, fix)) return fix;
        }

        return null;
    }
}

/// <summary><c>marks = (70 80 90)</c>: a list is given to a name, as any value is, with no space on either side of the =.</summary>
public sealed partial class BashListWithSpaces : ILocalFixRule
{
    public string Id => "bash-list-with-spaces";

    [GeneratedRegex(@"^(?<name>\s*(?:(?:local|declare|readonly|export)\s+(?:-\w+\s+)*)?[A-Za-z_]\w*)\s*=\s*\(")]
    private static partial Regex Given();

    public LocalFix? Propose(LocalFixContext context)
    {
        if (BashBlocks.Refused(context) is not var (source, masked, line, _) || Given().Match(masked[line - 1]) is not { Success: true } given) return null;

        var fix = LocalFix.ReplaceLine(Id, $"Write {given.Groups["name"].Value.Trim()}=( with no spaces round the =",
            "A variable is given its value with no space on either side of the =. With one, Bash took the name for a command, and a ( cannot come after that.",
            source.Path, line, $"{given.Groups["name"].Value}=({source.Lines[line - 1][given.Length..]}");
        return BashBlocks.ReadsWith(source, fix) ? fix : null;
    }
}

/// <summary>
/// "unexpected EOF while looking for matching `"'", or `)': text or a bracket never closed. An open quote runs on until the next one,
/// so the line Bash names is often below the line at fault - which is the one line with a quote left over.
/// </summary>
public sealed partial class BashNeverClosed : ILocalFixRule
{
    public string Id => "bash-never-closed";

    [GeneratedRegex(@"^unexpected EOF while looking for matching `(?<closer>.)'$")]
    private static partial Regex Message();

    public LocalFix? Propose(LocalFixContext context)
    {
        if (BashBlocks.Refused(context) is not var (source, masked, line, message) || Message().Match(message) is not { Success: true } said) return null;

        var closer = said.Groups["closer"].Value;
        if (closer == ")")
        {
            var (code, comment) = CodeText.SplitComment(source.Lines[line - 1], Syntax.Bash);
            var open = masked[line - 1].Count(letter => letter == '(') - masked[line - 1].Count(letter => letter == ')');
            if (open is < 1 or > 2) return null;

            return Closing(source, line, code + new string(')', open) + comment, $"Close the bracket with {new string(')', open)}",
                "The line opens a bracket and does not close it, so Bash read on to the end of the file looking for its ).");
        }

        // Each line on its own: only one with a quote left over can be where the text that ran on began.
        var fixes = Enumerable.Range(0, source.Count)
            .Where(index => source.Lines[index].Contains(closer, StringComparison.Ordinal))
            .Select(index => (index, Closed: ClosedOnItsOwnLine(source.Lines[index], closer[0])))
            .Where(line => line.Closed is not null)
            .Select(line => Closing(source, line.index + 1, line.Closed!, $"Close the text with {closer}",
                $"The {closer} on line {line.index + 1} opens text that nothing on the line closes, so everything after it was text too, up to the next {closer} - and the last one had none."))
            .OfType<LocalFix>()
            .ToList();
        return fixes is [var only] ? only : null;
    }

    private LocalFix? Closing(SourceFile source, int line, string changed, string title, string explanation)
    {
        var fix = LocalFix.ReplaceLine(Id, title, explanation, source.Path, line, changed);
        return BashBlocks.ReadsWith(source, fix) ? fix : null;
    }

    private static string? ClosedOnItsOwnLine(string line, char quote)
    {
        if (quote == '`') return line.Count(letter => letter == '`') % 2 == 1 ? line.TrimEnd() + '`' : null;

        string? open = null;
        CodeText.Mask(line, Syntax.Bash, ref open);
        return open == quote.ToString() ? LeftOpen.ClosedText(line, Syntax.Bash, '\\') : null;
    }
}

/// <summary>
/// "here-document at line 2 delimited by end-of-file (wanted `END')": the END that closes a here-document stands alone at its line's
/// start, with not even a space round it.
/// </summary>
public sealed partial class BashHereDocumentEnd : ILocalFixRule
{
    public string Id => "bash-here-document-end";

    [GeneratedRegex(@"^warning: here-document at line (?<line>\d+) delimited by end-of-file \(wanted `(?<end>[^']+)'\)$")]
    private static partial Regex Message();

    public LocalFix? Propose(LocalFixContext context)
    {
        if (context.Error is not { LanguageId: "bash", ExceptionType: BashParser.Warning } || Message().Match(context.Error.Message ?? "") is not { Success: true } said) return null;
        if (context.Read(context.Frame?.File) is not { } source) return null;

        var (opened, end) = (int.Parse(said.Groups["line"].Value), said.Groups["end"].Value);
        var index = Enumerable.Range(opened, Math.Max(0, source.Count - opened)).FirstOrDefault(line => source.Lines[line].Trim() == end && source.Lines[line] != end, -1);
        if (index < 0) return null;

        return LocalFix.ReplaceLine(Id, $"Put {end} at the start of its line, with nothing round it",
            $"The text that starts on line {opened} ends at a line that is {end} and nothing else, and the {end} on line {index + 1} has a space or a tab beside it. So Bash took it, " +
            "and every line after it, as more of the text.",
            source.Path, index + 1, end) with { ResolvesWarning = context.Error.Message };
    }
}
