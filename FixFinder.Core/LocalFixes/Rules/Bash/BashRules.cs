using System.Text.RegularExpressions;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Execution;
using FixFinder.Core.Parsing.Parsers;

namespace FixFinder.Core.LocalFixes.Rules;

/// <summary>What the Bash rules share: whether an error is Bash's, the script and line it is on, and the commands there are.</summary>
internal static partial class BashCode
{
    /// <summary>Commands a script can be given that are part of Bash, or come with it everywhere.</summary>
    public static readonly IReadOnlyList<string> Commands =
    [
        "alias", "awk", "basename", "bash", "break", "cat", "cd", "chmod", "command", "continue", "cp", "curl", "cut", "date", "declare", "diff",
        "dirname", "echo", "env", "eval", "exec", "exit", "export", "false", "find", "getopts", "git", "grep", "head", "kill", "let", "ln", "local",
        "ls", "mapfile", "mkdir", "mktemp", "mv", "printf", "pwd", "read", "readarray", "readonly", "return", "rm", "rmdir", "sed", "seq", "set",
        "shift", "shopt", "sleep", "sort", "source", "stat", "tail", "tar", "tee", "test", "touch", "tr", "trap", "true", "type", "uname", "uniq",
        "unset", "wait", "wc", "which", "whoami", "xargs",
    ];

    [GeneratedRegex(@"^-?\d+$")]
    public static partial Regex WholeNumber();

    [GeneratedRegex(@"^[A-Za-z_]\w*$")]
    public static partial Regex VariableName();

    public static (SourceFile Source, BashScript Script, int Line)? Locate(LocalFixContext context)
    {
        if (context.Error is not { LanguageId: "bash", ExceptionType: BashParser.RuntimeError } || context.Frame is not { Line: { } line } frame) return null;
        return context.Read(frame.File) is { } source && Execution.BashPrograms.IsBash(source.Path) && BashScript.Of(source) is { } script && line <= source.Count
            ? (source, script, line)
            : null;
    }

    /// <summary>The words of each [ ... ] on a line, without its brackets.</summary>
    public static IEnumerable<(BashSimple Command, IReadOnlyList<BashWord> Inside, bool Closed)> TestsOn(BashScript script, int line) =>
        from command in script.On<BashSimple>(line)
        where command.Named == "["
        let closed = command.Words[^1].Plain == "]"
        select (command, (IReadOnlyList<BashWord>)[.. command.Words.Skip(1).Take(command.Words.Count - (closed ? 2 : 1))], closed);

    /// <summary>Whether a word puts in a value outside quotes, which Bash then cuts up at its spaces, and drops when it is empty.</summary>
    public static bool PutsInUnquoted(BashWord word) => word.Parts.Any(part => part is BashParameter or BashCommandOutput);

    /// <summary>A word with the whole of it in double quotes, when it holds no quotes of its own.</summary>
    public static string? InQuotes(BashScript script, BashWord word) =>
        word.Parts.Any(part => part is BashSingleQuoted or BashDoubleQuoted) || script.Written(word).Contains('"') ? null : $"\"{script.Written(word)}\"";
}

/// <summary>
/// <c>mark = 70</c>: Bash takes a name with a space after it for a command, mark, given = and 70. A value is given with no spaces
/// round the =. A text of several words goes in quotes.
/// </summary>
public sealed partial class BashSpacesAroundEquals : ILocalFixRule
{
    public string Id => "bash-spaces-around-equals";

    [GeneratedRegex(@"^(?<word>\S+): command not found$")]
    internal static partial Regex NotFound();

    public LocalFix? Propose(LocalFixContext context)
    {
        if (NotFound().Match(context.Error.Message ?? "") is not { Success: true } said || BashCode.Locate(context) is not var (source, script, line)) return null;

        foreach (var command in script.On<BashSimple>(line))
        {
            var words = command.Words;

            // total= 5: total given nothing, for a command named 5.
            if (command.Assignments is [.., { Value: null or { Parts.Count: 0 }, Items: null, Adds: false } empty] && words is [var only] &&
                BashSyntaxParser.WithoutQuotes(only) == said.Groups["word"].Value && script.Text[empty.End..only.Start].Trim().Length == 0)
            {
                return script.Changed(Id, $"Take out the space after {empty.Name}=",
                    $"Bash reads `{script.Text[empty.Start..only.End]}` as {empty.Name} given nothing, for as long as a command named " +
                    $"{script.Written(only)} runs. With no space, {empty.Name} is given {script.Written(only)}.",
                    source.Path, (empty.End, only.Start, ""));
            }

            if (words.Count < 2 || words[0].Plain is not { } name || name != said.Groups["word"].Value || !BashCode.VariableName().IsMatch(name)) continue;
            if (words[1].Parts[0] is not BashPlain { Text: var equals } || !equals.StartsWith('=') || equals.StartsWith("==", StringComparison.Ordinal)) continue;

            var valueFrom = equals == "=" && words[1].Parts.Count == 1 ? words.Count > 2 ? words[2].Start : words[1].End : words[1].Start + 1;
            var value = script.Text[valueFrom..words[^1].End];
            var several = words.Count(word => word.Start >= valueFrom) > 1;
            if (several && value.IndexOfAny(['"', '\'', '`', '$', '\\']) >= 0) return null;

            return script.Changed(Id, $"Write {name}= with no spaces round the =",
                $"Bash takes a name followed by a space for a command, so it looked for one named {name} and gave it = and the value. " +
                $"A variable is given its value with no space on either side of the =.",
                source.Path, (words[0].Start, words[^1].End, $"{name}={(several ? $"\"{value}\"" : value)}"));
        }

        return null;
    }
}

/// <summary><c>$mark=70</c>: $mark is what mark holds, put in before the line is read, so Bash looks for a command named =70. The $ is taken off.</summary>
public sealed class BashDollarBeforeAssignment : ILocalFixRule
{
    public string Id => "bash-dollar-before-assignment";

    public LocalFix? Propose(LocalFixContext context)
    {
        if (!(context.Error.Message ?? "").EndsWith(": command not found", StringComparison.Ordinal) || BashCode.Locate(context) is not var (source, script, line)) return null;

        foreach (var command in script.On<BashSimple>(line))
        {
            if (command.Words.FirstOrDefault()?.Parts is not [BashParameter { Braced: false } parameter, BashPlain { Text: var text }, ..] ||
                !text.StartsWith('=') || !BashCode.VariableName().IsMatch(parameter.Name)) continue;

            return script.Changed(Id, $"Write {parameter.Name}= without the $",
                $"${parameter.Name} is what {parameter.Name} holds, which Bash puts in before it reads the line - so it saw no name being given a " +
                $"value, and looked for a command. A variable is written without its $ when it is given a value, and with it when its value is read.",
                source.Path, (parameter.Start, parameter.Start + 1, ""));
        }

        return null;
    }
}

/// <summary>
/// <c>$((count++))</c> on its own: $(( )) puts the number it works out in its place, and Bash then runs that number as a command.
/// Without the $, (( )) only works it out.
/// </summary>
public sealed partial class BashDollarDoubleBrackets : ILocalFixRule
{
    public string Id => "bash-dollar-double-brackets";

    [GeneratedRegex(@"^-?\d+: command not found$")]
    private static partial Regex NumberNotFound();

    public LocalFix? Propose(LocalFixContext context)
    {
        if (!NumberNotFound().IsMatch(context.Error.Message ?? "") || BashCode.Locate(context) is not var (source, script, line)) return null;

        foreach (var command in script.On<BashSimple>(line))
        {
            if (command is not { Assignments: [], Words: [{ Parts: [BashWorkedOut { Value: BashStep or BashArithmeticAssign } worked] }] }) continue;

            return script.Changed(Id, $"Write {script.Text[(worked.Start + 1)..worked.End]} without the $",
                $"{script.Written(worked)} works out a number and puts it in its place, so Bash then ran that number as a command. " +
                "(( )) without the $ only works it out, which is all a line of its own needs.",
                source.Path, (worked.Start, worked.Start + 1, ""));
        }

        return null;
    }
}

/// <summary><c>[$mark -gt 50 ]</c>: [ is a command, so it needs a space after it; without one Bash looks for a command named [70.</summary>
public sealed partial class BashSpaceAfterBracket : ILocalFixRule
{
    public string Id => "bash-space-after-bracket";

    [GeneratedRegex(@"^(?<bracket>\[\[?).+: command not found$")]
    private static partial Regex Message();

    public LocalFix? Propose(LocalFixContext context)
    {
        if (Message().Match(context.Error.Message ?? "") is not { Success: true } said || BashCode.Locate(context) is not var (source, script, line)) return null;

        var bracket = said.Groups["bracket"].Value;
        foreach (var command in script.On<BashSimple>(line))
        {
            if (command.Words.Count < 2 || command.Words[0] is not { } first || !script.Written(first).StartsWith(bracket, StringComparison.Ordinal)) continue;

            return script.Changed(Id, $"Put a space after {bracket}",
                $"{bracket} is a word of its own to Bash, as a command is, so it needs a space after it. Without one, Bash put the value in beside " +
                $"it and looked for a command of that whole name.",
                source.Path, (first.Start + bracket.Length, first.Start + bracket.Length, " "));
        }

        return null;
    }
}

/// <summary>
/// "[: missing `]'". <c>[ $mark -gt 50]</c>: the closing ] is an argument of [, so it needs a space before it. <c>[ a &amp;&amp; b
/// ]</c>: &amp;&amp; ends the command before it, so each side needs brackets of its own.
/// </summary>
public sealed class BashTestNeverClosed : ILocalFixRule
{
    public string Id => "bash-test-never-closed";

    public LocalFix? Propose(LocalFixContext context)
    {
        if (context.Error.Message is not "[: missing `]'" || BashCode.Locate(context) is not var (source, script, line)) return null;

        foreach (var (command, inside, closed) in BashCode.TestsOn(script, line))
        {
            if (closed || inside.Count == 0) continue;

            if (inside[^1].Parts[^1] is BashPlain { Text: var last } && last.EndsWith(']') && script.Written(inside[^1]).Length > 1)
            {
                return script.Changed(Id, "Put a space before ]",
                    "The ] that closes [ is a word of its own to Bash, the last one [ is given, so it needs a space before it. Without one it was " +
                    $"part of {script.Written(inside[^1])}, and [ was never closed.",
                    source.Path, (command.End - 1, command.End - 1, " "));
            }

            foreach (var both in script.On<BashAndOr>(line))
            {
                if (!ReferenceEquals(both.Left.Command, command) || both.Right.Command is not BashSimple { Words: { Count: > 2 } right } || right[^1].Plain != "]") continue;
                var joined = both.WhenItSucceeds ? "&&" : "||";

                return script.Changed(Id, $"Give each side of {joined} brackets of its own",
                    $"To Bash, {joined} ends the command before it and starts another, so [ was given only what stands before the {joined} and never its ]. " +
                    $"Each side is a [ ] of its own, joined by {joined}.",
                    source.Path, (both.Left.End, both.Left.End, " ]"), (both.Right.Start, both.Right.Start, "[ "));
            }
        }

        return null;
    }
}

/// <summary>"ehco: command not found": the one command, or function of the script's, within a letter or two of the name.</summary>
public sealed class BashNearestCommand : ILocalFixRule
{
    public string Id => "bash-nearest-command";

    public LocalFix? Propose(LocalFixContext context)
    {
        if (BashSpacesAroundEquals.NotFound().Match(context.Error.Message ?? "") is not { Success: true } said ||
            BashCode.Locate(context) is not var (source, script, line)) return null;

        var name = said.Groups["word"].Value;
        if (!BashCode.VariableName().IsMatch(name.Replace('-', '_')) || script.Functions.ContainsKey(name)) return null;
        if (script.On<BashSimple>(line).Where(command => command.Named == name && !GivesAValue(command)).ToList() is not [var written]) return null;

        var own = script.Functions.Keys.ToList();
        if (CodeText.Nearest(name, own.Concat(BashCode.Commands), own) is not { } right) return null;

        return script.Changed(Id, $"Change {name} to {right}",
            $"There is no command named {name}, and the script makes no function of that name. " +
            (own.Contains(right) ? $"It makes one named {right}, on line {script.LineOf(script.Functions[right].Start)}" : $"{right} is a command") +
            ", and is the only name within a letter or two of it.",
            source.Path, (written.Words[0].Start, written.Words[0].End, right));
    }

    /// <summary>mark = 70 is a value given with spaces round its =, not a command misspelt.</summary>
    private static bool GivesAValue(BashSimple command) => command.Words.Count > 1 && command.Words[1].Parts[0] is BashPlain { Text: var next } && next.StartsWith('=');
}

/// <summary>
/// "greet: command not found", where the script makes greet further down: Bash reads a script a command at a time, so a function is
/// there only below where it is made. The function goes above the call.
/// </summary>
public sealed class BashFunctionMadeLater : ILocalFixRule
{
    /// <summary>The most lines a function is moved over: further than this, the script is better put in order by hand.</summary>
    private const int MostLinesMoved = 80;

    public string Id => "bash-function-made-later";

    public LocalFix? Propose(LocalFixContext context)
    {
        if (BashSpacesAroundEquals.NotFound().Match(context.Error.Message ?? "") is not { Success: true } said ||
            BashCode.Locate(context) is not var (source, script, line)) return null;

        var name = said.Groups["word"].Value;
        var calledIn = script.Statements.FirstOrDefault(statement => script.LineOf(statement.Start) <= line && script.LineOf(statement.End - 1) >= line);
        var madeIn = script.Statements.FirstOrDefault(statement => statement.Command is BashFunction made && made.Name == name);
        if (calledIn is null || calledIn.Command is BashFunction || madeIn is null || madeIn.Start < calledIn.End) return null;

        var (callLine, firstLine, lastLine) = (script.LineOf(calledIn.Start), script.LineOf(madeIn.Start), script.LineOf(madeIn.End - 1));
        var aloneOnItsLines = script.Statements.All(other => ReferenceEquals(other, madeIn) || script.LineOf(other.End - 1) < firstLine || script.LineOf(other.Start) > lastLine);
        if (!aloneOnItsLines || lastLine - callLine > MostLinesMoved) return null;

        // The comment above a function goes with it.
        while (firstLine - 1 > callLine && source.Lines[firstLine - 2].TrimStart().StartsWith('#')) firstLine--;

        var lines = source.Lines;
        return new LocalFix
        {
            RuleId = Id, Title = $"Move {name} above line {callLine}, where it is first called",
            Explanation = $"Bash reads a script a command at a time and runs each before it reads the next, so on line {callLine} there was no {name} yet: it is " +
                          $"made on line {script.LineOf(madeIn.Start)}, below. A function goes above the first line that calls it.",
            File = source.Path, StartLine = callLine, RemoveCount = lastLine - callLine + 1,
            NewLines = [.. lines.Skip(firstLine - 1).Take(lastLine - firstLine + 1), "", .. lines.Skip(callLine - 1).Take(firstLine - callLine)],
        };
    }
}

/// <summary>
/// <c>result=add 2 3</c>: Bash reads it as result given the text add, for as long as a command named 2 runs. What a command prints is
/// put in with $( ).
/// </summary>
public sealed class BashOutputNotTaken : ILocalFixRule
{
    public string Id => "bash-output-not-taken";

    public LocalFix? Propose(LocalFixContext context)
    {
        if (BashSpacesAroundEquals.NotFound().Match(context.Error.Message ?? "") is not { Success: true } said ||
            BashCode.Locate(context) is not var (source, script, line)) return null;

        foreach (var command in script.On<BashSimple>(line))
        {
            if (command is not { Assignments: [{ Adds: false, Item: null, Value: { Plain: { } called } value } given], Words: [var first, ..] words }) continue;
            if (BashSyntaxParser.WithoutQuotes(first) != said.Groups["word"].Value) continue;
            if (!script.Functions.ContainsKey(called) && !BashCode.Commands.Contains(called)) continue;

            return script.Changed(Id, $"Put $( ) round {called} and what it is given",
                $"Bash reads `{script.Written(command)}` as {given.Name} given the text {called}, for as long as a command named " +
                $"{script.Written(first)} runs. $( ) runs {called}, and puts what it prints in its place.",
                source.Path, (value.Start, words[^1].End, $"$({script.Text[value.Start..words[^1].End]})"));
        }

        return null;
    }
}

/// <summary>
/// "[: mark: integer expected", at <c>[ mark -gt 50 ]</c>: without its $, mark is the text "mark". And "[: yes: integer expected", at
/// <c>[ "$answer" -eq "yes" ]</c>: -eq asks whether two whole numbers are equal, and = whether two texts are.
/// </summary>
public sealed partial class BashIntegerExpected : ILocalFixRule
{
    public string Id => "bash-integer-expected";

    [GeneratedRegex(@"^\[: (?<text>.*): integer(?: expression)? expected$")]
    private static partial Regex Message();

    public LocalFix? Propose(LocalFixContext context)
    {
        if (Message().Match(context.Error.Message ?? "") is not { Success: true } said || BashCode.Locate(context) is not var (source, script, line)) return null;

        var text = said.Groups["text"].Value;
        foreach (var (_, inside, _) in BashCode.TestsOn(script, line))
        {
            if (inside is not [var left, { Plain: { } asked } comparison, var right]) continue;

            foreach (var side in new[] { left, right })
            {
                if (side.Plain != text || !script.Given.Contains(text)) continue;
                return script.Changed(Id, $"Write ${text}",
                    $"Without a $, {text} is only the text \"{text}\", which is no whole number. ${text} is what the variable {text} holds.",
                    source.Path, (side.Start, side.End, $"\"${text}\""));
            }

            // An empty value: what it is to count as is the writer's to say, and 0 is what (( )) takes it for.
            if (text.Trim().Length == 0 && new[] { left, right }.Select(side => (Side: side, Empty: Alone(side))).FirstOrDefault(side => side.Empty is not null) is { Empty: { } empty } found)
            {
                return script.Changed(Id, $"Count {empty.Name} as 0 when it is empty",
                    $"{empty.Name} held nothing here, and nothing is no whole number. ${{{empty.Name}:-0}} is what it holds, and 0 when that is nothing. Change the 0 to whatever an empty one should count as.",
                    source.Path, (found.Side.Start, found.Side.End, $"\"${{{empty.Name}:-0}}\"")) is { } counted
                    ? counted with { OnlyStopsTheFailure = true }
                    : null;
            }

            if (asked is not ("-eq" or "-ne")) continue;
            var written = new[] { left, right }.FirstOrDefault(side => side.Parts.All(part => part is BashPlain or BashSingleQuoted || part is BashDoubleQuoted { Parts: [BashPlain] }) &&
                                                                       BashSyntaxParser.WithoutQuotes(side) == text);
            if (written is null) continue;

            var textual = asked == "-eq" ? "=" : "!=";
            return script.Changed(Id, $"Compare the two texts with {textual}",
                $"{asked} compares whole numbers, and \"{text}\" is not one. Whether two texts are {(asked == "-eq" ? "the same" : "different")} is asked with {textual}.",
                source.Path, (comparison.Start, comparison.End, textual));
        }

        return null;

        static BashParameter? Alone(BashWord side) => side.Parts switch
        {
            [BashParameter { Asked: BashAsked.Value, Operator: null, Item: null } parameter] => parameter,
            [BashDoubleQuoted { Parts: [BashParameter { Asked: BashAsked.Value, Operator: null, Item: null } quoted] }] => quoted,
            _ => null,
        };
    }
}

/// <summary>
/// "[: =: unary operator expected" and "[: too many arguments", at <c>[ $name = "Ada" ]</c>, and "cd: too many arguments": outside
/// quotes, what a variable holds is cut up at its spaces, and is no word at all when it is empty. In quotes it is always one.
/// </summary>
public sealed partial class BashQuoteTheValue : ILocalFixRule
{
    public string Id => "bash-quote-the-value";

    [GeneratedRegex(@"^(?:\[: (?:(?:=|==|!=): unary operator expected|too many arguments)|(?<command>cd): too many arguments)$")]
    private static partial Regex Message();

    public LocalFix? Propose(LocalFixContext context)
    {
        if (Message().Match(context.Error.Message ?? "") is not { Success: true } said || BashCode.Locate(context) is not var (source, script, line)) return null;

        var commands = said.Groups["command"].Success
            ? script.On<BashSimple>(line).Where(command => command.Named == "cd").Select(command => command.Words.Skip(1)).ToList()
            : BashCode.TestsOn(script, line).Select(test => test.Inside.AsEnumerable()).ToList();

        foreach (var words in commands)
        {
            var unquoted = words.Where(BashCode.PutsInUnquoted).ToList();
            if (unquoted.Count == 0 || unquoted.Any(word => BashCode.InQuotes(script, word) is null)) continue;

            var named = string.Join(" and ", unquoted.Select(script.Written));
            return script.Changed(Id, $"Put {named} in quotes",
                $"Outside quotes, Bash cuts what {named} {(unquoted.Count == 1 ? "gives" : "give")} into words at its spaces, and leaves no word at all when it is " +
                "empty, so the command was given too many words or too few. In double quotes it is one word, whatever it holds.",
                source.Path, [.. unquoted.Select(word => (word.Start, word.End, BashCode.InQuotes(script, word)!))]);
        }

        return null;
    }
}

/// <summary>
/// <c>if [ grep -q Ada names.txt ]</c>: [ ] asks questions about texts, numbers and files, and runs nothing. if runs a command itself,
/// and takes its answer.
/// </summary>
public sealed class BashCommandInBrackets : ILocalFixRule
{
    private static readonly HashSet<string> Answering = new(StringComparer.Ordinal) { "grep", "egrep", "fgrep", "cmp", "diff", "command", "which", "type", "test", "ping", "git", "curl", "find" };

    public string Id => "bash-command-in-brackets";

    public LocalFix? Propose(LocalFixContext context)
    {
        if (!(context.Error.Message ?? "").StartsWith("[: ", StringComparison.Ordinal) || BashCode.Locate(context) is not var (source, script, line)) return null;

        foreach (var (command, inside, closed) in BashCode.TestsOn(script, line))
        {
            if (!closed || inside.Count < 2 || inside[0].Plain is not { } called || !Answering.Contains(called) && !script.Functions.ContainsKey(called)) continue;
            if (inside[1].Plain is "=" or "==" or "!=" or "-eq" or "-ne" or "-lt" or "-le" or "-gt" or "-ge") continue;

            return script.Changed(Id, $"Take [ ] from round {called}",
                $"[ ] asks a question about texts, numbers or files, and runs no command: {called} was only a text in it. if runs a command itself, and takes " +
                "whether it succeeded as the answer.",
                source.Path, (command.Words[0].Start, inside[0].Start, ""), (inside[^1].End, command.End, ""));
        }

        return null;
    }
}

/// <summary>"totl: unbound variable", under set -u: the one variable the script does give a value within a letter or two of the name.</summary>
public sealed partial class BashNearestVariable : ILocalFixRule
{
    public string Id => "bash-nearest-variable";

    [GeneratedRegex(@"^(?<name>[A-Za-z_]\w*): unbound variable$")]
    private static partial Regex Message();

    public LocalFix? Propose(LocalFixContext context)
    {
        if (Message().Match(context.Error.Message ?? "") is not { Success: true } said || BashCode.Locate(context) is not var (source, script, line)) return null;

        var name = said.Groups["name"].Value;
        if (script.Given.Contains(name) || CodeText.Nearest(name, script.Given) is not { } right) return null;

        var read = script.Covering<BashParameter>(line).Where(parameter => parameter.Name == name).Select(parameter => script.Text.IndexOf(name, parameter.Start, StringComparison.Ordinal))
            .Concat(script.Covering<BashArithmeticName>(line).Where(variable => variable.Name == name).Select(variable => variable.Start))
            .Where(at => script.LineOf(at) == line).ToList();
        if (read.Count == 0) return null;

        return script.Changed(Id, $"Change {name} to {right}",
            $"The script gives no variable named {name} a value, and set -u stops it at one. {right} is the only variable it does give a value that is within a letter or two of the name.",
            source.Path, [.. read.Select(at => (at, at + name.Length, right))]);
    }
}

/// <summary>"division by 0": the divisor is asked about first, and 0 given when it is 0.</summary>
public sealed partial class BashDivisionGuard : ILocalFixRule
{
    public string Id => "bash-division-guard";

    [GeneratedRegex(@": division by 0 \(error token is ")]
    private static partial Regex Message();

    /// <summary>A line that is one command and no more, with one $(( )) in it: average=$(( total / count )), or echo $(( total / count )).</summary>
    [GeneratedRegex(@"^(?<indent>\s*)(?!(?:if|elif|else|then|while|until|for|do|case|select|function|time)\b|!)(?<before>[^;|&{}<>()$`#]*)\$\(\((?<worked>.*)\)\)(?<after>[^;|&{}<>()$`#]*?)\s*$")]
    private static partial Regex AskedWithIf();

    public LocalFix? Propose(LocalFixContext context)
    {
        if (!Message().IsMatch(context.Error.Message ?? "") || BashCode.Locate(context) is not var (source, script, line)) return null;

        foreach (var worked in script.Covering<BashWorkedOut>(line))
        {
            var divisions = BashScript.Within(worked.Value).OfType<BashArithmeticBinary>().Where(binary => binary.Operator is "/" or "%").ToList();
            if (divisions is not [{ Right: BashArithmeticName or BashArithmeticWord } division]) continue;

            var divisor = script.Written(division.Right).Trim();
            var whole = script.Written(worked.Value).Trim();
            if (BashPrograms.IsBefore4)
                return AskedWithIf().Match(source.Lines[line - 1]) is { Success: true } given && given.Groups["worked"].Value.Trim() == whole
                    ? LocalFix.ReplaceLine(Id, $"Give an answer for when {divisor} is 0",
                        $"A number divided by 0 has no answer, so Bash gave up the command. Whether {divisor} is 0 is asked first, and 0 given when it is. " +
                        "Change that 0 to whatever an empty case should give. The Bash here works out both sides of a ? inside $(( )), so an if asks instead.",
                        source.Path, line, $"{given.Groups["indent"].Value}if (( {divisor} == 0 )); then {given.Groups["before"].Value}0{given.Groups["after"].Value}; else {source.Lines[line - 1].Trim()}; fi") with { OnlyStopsTheFailure = true }
                    : null;

            return script.Changed(Id, $"Give an answer for when {divisor} is 0",
                $"A number divided by 0 has no answer, so Bash gave up the command. Whether {divisor} is 0 is asked first, and 0 given when it is. " +
                "Change that 0 to whatever an empty case should give.",
                source.Path, (worked.Value.Start, worked.Value.End, script.Written(worked.Value).Replace(whole, $"{divisor} == 0 ? 0 : {whole}", StringComparison.Ordinal))) is { } fix
                ? fix with { OnlyStopsTheFailure = true }
                : null;
        }

        // if (( number % divisor == 0 )): a question, whose answer for a divisor of 0 is no.
        foreach (var question in script.Covering<BashArithmeticCommand>(line))
        {
            var divisions = BashScript.Within(question.Value).OfType<BashArithmeticBinary>().Where(binary => binary.Operator is "/" or "%").ToList();
            if (question.Value is not BashArithmeticBinary { Operator: "==" or "!=" or "<" or ">" or "<=" or ">=" or "&&" } || divisions is not [{ Right: BashArithmeticName or BashArithmeticWord } division]) continue;

            var divisor = script.Written(division.Right).Trim();
            if (BashPrograms.IsBefore4)
            {
                var opens = source.Lines[line - 1].IndexOf("((", StringComparison.Ordinal);
                if (opens < 0 || source.Lines[line - 1][..opens].TrimEnd().EndsWith('!') || source.Lines[line - 1].IndexOf("((", opens + 2, StringComparison.Ordinal) >= 0) return null;
                return LocalFix.ReplaceLine(Id, $"Ask first whether {divisor} is 0",
                    $"A number divided by 0 has no answer, so Bash gave up the command. With (( {divisor} != 0 )) before it, the division is worked out only when {divisor} is not 0, and the answer for 0 is no.",
                    source.Path, line, source.Lines[line - 1].Insert(opens, $"(( {divisor} != 0 )) && ")) with { OnlyStopsTheFailure = true };
            }

            return script.Changed(Id, $"Ask first whether {divisor} is 0",
                $"A number divided by 0 has no answer, so Bash gave up the command. With {divisor} != 0 before the &&, the division is worked out only when {divisor} is not 0, and the answer for 0 is no.",
                source.Path, (question.Value.Start, question.Value.Start, $"{divisor} != 0 && ")) is { } fix
                ? fix with { OnlyStopsTheFailure = true }
                : null;
        }

        return null;
    }
}

/// <summary>
/// An error whose cause is a mistake the checks that read the script know: 70, is no number because a list was written with commas.
/// The change is that mistake's own.
/// </summary>
public sealed partial class BashMistakeBehindIt : ILocalFixRule
{
    public string Id => "bash-mistake-behind-it";

    [GeneratedRegex(@"operand expected \(error token is ""[^""]*,\s*""\)$")]
    private static partial Regex CommaLeftOver();

    [GeneratedRegex(@"^\[: -?\d+(?:[-+*/%]-?\d+)+: integer(?: expression)? expected$")]
    private static partial Regex SumAsText();

    [GeneratedRegex(@": numeric argument required$")]
    private static partial Regex TextReturned();

    [GeneratedRegex(@": division by 0 |^\[: : integer(?: expression)? expected$")]
    private static partial Regex NothingWhereANumberWas();

    public LocalFix? Propose(LocalFixContext context)
    {
        if (context.Error.Message is not { } message || BashCode.Locate(context) is not var (source, script, line)) return null;

        var (mistake, onThisLine) = CommaLeftOver().IsMatch(message) ? ("logic-bash-list-with-commas", false)
            : SumAsText().IsMatch(message) ? ("logic-bash-sum-kept-as-text", false)
            : TextReturned().IsMatch(message) ? ("logic-bash-answer-returned-not-printed", true)
            : NothingWhereANumberWas().IsMatch(message) ? ("logic-bash-misspelt-name", true)
            : ("", false);
        if (mistake.Length == 0) return null;

        // More than one of them, and which one this error is from cannot be told.
        var found = Logic.LogicPatterns.All.Single(check => check.Id == mistake).Find(source).Where(finding => !onThisLine || finding.Line == line).ToList();
        return found is [{ Fix: { } fix }] ? fix : null;
    }
}

/// <summary>
/// "08: value too great for base": a number that starts with 0 is read in base 8, which has no 8 or 9 - so the months and days of a
/// date work until August. 10# before it has it read in base 10.
/// </summary>
public sealed partial class BashNumberInBaseEight : ILocalFixRule
{
    public string Id => "bash-number-in-base-eight";

    [GeneratedRegex(@"(?<number>0\d+): value too great for base")]
    private static partial Regex Message();

    public LocalFix? Propose(LocalFixContext context)
    {
        if (Message().Match(context.Error.Message ?? "") is not { Success: true } said || BashCode.Locate(context) is not var (source, script, line)) return null;

        var number = said.Groups["number"].Value;
        if (script.On<BashNumber>(line).Where(written => written.Text == number).ToList() is [var literal])
        {
            return script.Changed(Id, $"Write {number.TrimStart('0')}, without the 0 in front",
                $"A number written with a 0 in front is read in base 8, where there is no 8 or 9, so {number} is no number.",
                source.Path, (literal.Start, literal.End, number.TrimStart('0')));
        }

        var names = script.On<BashArithmetic>(line).Where(value => value is BashArithmeticName { Item: null } or BashArithmeticWord { Word.Parts: [BashParameter { Asked: BashAsked.Value, Operator: null }] }).ToList();
        if (names.Select(script.Written).Distinct().Count() != 1) return null;

        // A name being given a value cannot have 10# before it.
        if (script.On<BashArithmeticAssign>(line).Any(assign => names.Contains(assign.Target)) || script.On<BashStep>(line).Any()) return null;

        var written = script.Written(names[0]);
        var asValue = names[0] is BashArithmeticName ? "$" + written : written;
        return script.Changed(Id, $"Write 10#{asValue}, to have it read in base 10",
            $"{written} held {number}, and a number with a 0 in front is read in base 8, where there is no 8 or 9. 10# in front has it read in base 10, whatever it starts with.",
            source.Path, [.. names.Select(name => (name.Start, name.End, $"10#{asValue}"))]);
    }
}

/// <summary>"2.5: arithmetic syntax error": Bash works out whole numbers only. awk, which every system with Bash has, works out decimals.</summary>
public sealed partial class BashDecimalWithAwk : ILocalFixRule
{
    public string Id => "bash-decimal-with-awk";

    [GeneratedRegex(@"invalid arithmetic operator \(error token is ""\.\d")]
    private static partial Regex Message();

    [GeneratedRegex(@"\$\(\((?<worked>(?:[^()]|\((?:[^()])*\))*)\)\)")]
    private static partial Regex WorkedOut();

    [GeneratedRegex(@"^[\w\s$.+*/%()-]+$")]
    private static partial Regex OnlySums();

    [GeneratedRegex(@"(?<![\w$.])(?<name>[A-Za-z_]\w*)")]
    private static partial Regex Name();

    public LocalFix? Propose(LocalFixContext context)
    {
        if (!Message().IsMatch(context.Error.Message ?? "") || BashCode.Locate(context) is not var (source, script, line)) return null;

        var text = source.Lines[line - 1];
        if (WorkedOut().Matches(text) is not [var worked] || worked.Groups["worked"].Value is not { } sum || !OnlySums().IsMatch(sum)) return null;
        if (CodeText.Mask(text, Syntax.Bash)[worked.Index] == ' ') return null;

        var shown = Name().Replace(sum.Trim(), "$$${name}");
        return LocalFix.ReplaceLine(Id, "Work the decimal out with awk",
            "Bash works out whole numbers only, so it stopped at the point. awk works out decimals: it is given the same sum, with the values put in, " +
            "and prints the answer.",
            source.Path, line, text[..worked.Index] + $"$(awk \"BEGIN {{ print {shown} }}\")" + text[(worked.Index + worked.Length)..]);
    }
}

/// <summary>"local: can only be used in a function": outside one, a variable is given its value without local.</summary>
public sealed class BashLocalOutsideFunction : ILocalFixRule
{
    public string Id => "bash-local-outside-function";

    public LocalFix? Propose(LocalFixContext context)
    {
        if (context.Error.Message is not "local: can only be used in a function" || BashCode.Locate(context) is not var (source, script, line)) return null;
        if (script.On<BashSimple>(line).Where(command => command.Named == "local").ToList() is not [{ Declared: [var declared, ..], Words.Count: 1 } command]) return null;

        return script.Changed(Id, "Take out local",
            "local makes a variable that lasts only while the function it is in runs, and this line is in none, so Bash refused it and gave the variable nothing.",
            source.Path, (command.Words[0].Start, declared.Start, ""));
    }
}

/// <summary>"return: can only `return' from a function or sourced script": a script is ended by exit.</summary>
public sealed class BashReturnOutsideFunction : ILocalFixRule
{
    public string Id => "bash-return-outside-function";

    public LocalFix? Propose(LocalFixContext context)
    {
        if (!(context.Error.Message ?? "").StartsWith("return: can only `return' from a function", StringComparison.Ordinal) ||
            BashCode.Locate(context) is not var (source, script, line)) return null;
        if (script.On<BashSimple>(line).Where(command => command.Named == "return").ToList() is not [var command]) return null;

        return script.Changed(Id, "Write exit, which ends the script",
            "return goes back from a function to the line that called it, and this line is in none, so Bash refused it and went on to the next. exit ends the script there.",
            source.Path, (command.Words[0].Start, command.Words[0].End, "exit"));
    }
}

/// <summary>"${name.upper()}: bad substitution": what Bash writes for the change of case, or the length, other languages ask a text for.</summary>
public sealed partial class BashOtherLanguagesMethod : ILocalFixRule
{
    public string Id => "bash-other-languages-method";

    [GeneratedRegex(@"^\$\{(?<name>[A-Za-z_]\w*)\.(?<method>\w+)(?:\(\))?\}: bad substitution$")]
    private static partial Regex Message();

    public LocalFix? Propose(LocalFixContext context)
    {
        if (Message().Match(context.Error.Message ?? "") is not { Success: true } said || BashCode.Locate(context) is not var (source, _, line)) return null;

        var name = said.Groups["name"].Value;
        var (written, gives) = said.Groups["method"].Value switch
        {
            // Bash 3.2 has no marks for a change of case, and tr does it in any.
            "upper" or "toUpperCase" or "upcase" or "ToUpper" when BashPrograms.IsBefore4 => ($"$(echo \"${name}\" | tr '[:lower:]' '[:upper:]')", "in capitals"),
            "lower" or "toLowerCase" or "downcase" or "ToLower" when BashPrograms.IsBefore4 => ($"$(echo \"${name}\" | tr '[:upper:]' '[:lower:]')", "in small letters"),
            "upper" or "toUpperCase" or "upcase" or "ToUpper" => ($"${{{name}^^}}", "in capitals"),
            "lower" or "toLowerCase" or "downcase" or "ToLower" => ($"${{{name},,}}", "in small letters"),
            "length" or "len" or "size" or "Length" => ($"${{#{name}}}", "as how many characters it has"),
            _ => ("", ""),
        };
        if (written.Length == 0) return null;

        var refused = (context.Error.Message ?? "")[..^": bad substitution".Length];
        var text = source.Lines[line - 1];
        if (text.IndexOf(refused, StringComparison.Ordinal) is var at && (at < 0 || text.IndexOf(refused, at + 1, StringComparison.Ordinal) >= 0)) return null;

        return LocalFix.ReplaceLine(Id, $"Write {written}",
            $"A value in Bash has no methods to call: {written} gives {name} {gives}.",
            source.Path, line, text[..at] + written + text[(at + refused.Length)..]);
    }
}
