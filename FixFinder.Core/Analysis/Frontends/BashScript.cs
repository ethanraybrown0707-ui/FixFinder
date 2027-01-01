using System.Runtime.CompilerServices;
using FixFinder.Core.LocalFixes;

namespace FixFinder.Core.Analysis.Frontends;

/// <summary>A Bash script read into its tree, with where each part of it stands and the names and functions it makes.</summary>
internal sealed class BashScript
{
    private static readonly ConditionalWeakTable<SourceFile, StrongBox<BashScript?>> AlreadyRead = new();

    private readonly List<int> _lineStarts = [0];

    private BashScript(string text)
    {
        Text = text;
        for (var at = 0; at < text.Length; at++)
            if (text[at] == '\n') _lineStarts.Add(at + 1);

        Statements = BashSyntaxParser.Read(text);
        Everything = [.. Statements.SelectMany(Within)];
        foreach (var function in Everything.OfType<BashFunction>()) Functions.TryAdd(function.Name, function);
        foreach (var name in Everything.SelectMany(GivenBy)) Given.Add(name);
    }

    public string Text { get; }

    public IReadOnlyList<BashStatement> Statements { get; }

    /// <summary>Every part of the script, each before what is inside it.</summary>
    public IReadOnlyList<BashNode> Everything { get; }

    public Dictionary<string, BashFunction> Functions { get; } = new(StringComparer.Ordinal);

    /// <summary>Every variable the script gives a value, however it does.</summary>
    public HashSet<string> Given { get; } = new(StringComparer.Ordinal);

    /// <summary>The script's tree, or null when it cannot be read as Bash. A file read once is not read again.</summary>
    public static BashScript? Of(SourceFile source) => AlreadyRead.GetValue(source, static file => new StrongBox<BashScript?>(Read(string.Join('\n', file.Lines)))).Value;

    public static BashScript? Read(string text)
    {
        try
        {
            return new BashScript(text);
        }
        catch (BashNotReadException)
        {
            return null;
        }
    }

    /// <summary>The line a character of the script is on, from 1.</summary>
    public int LineOf(int place)
    {
        var found = _lineStarts.BinarySearch(place);
        return found >= 0 ? found + 1 : ~found;
    }

    /// <summary>How far along its line a character is, from 0.</summary>
    public int ColumnOf(int place) => place - _lineStarts[LineOf(place) - 1];

    /// <summary>A part of the script as it is written.</summary>
    public string Written(BashNode part) => Text[part.Start..part.End];

    /// <summary>Every part of one kind that begins on a line.</summary>
    public IEnumerable<T> On<T>(int line) where T : BashNode => Everything.OfType<T>().Where(part => LineOf(part.Start) == line);

    /// <summary>Every part of one kind a line is inside, or that is on it.</summary>
    public IEnumerable<T> Covering<T>(int line) where T : BashNode =>
        Everything.OfType<T>().Where(part => LineOf(part.Start) <= line && LineOf(Math.Max(part.Start, part.End - 1)) >= line);

    /// <summary>
    /// The change that puts new text in place of parts of the script, as the lines it changes: each replacement is where it starts
    /// and ends, and what goes there. Null when it would change nothing.
    /// </summary>
    public LocalFix? Changed(string ruleId, string title, string explanation, string file, params (int Start, int End, string Text)[] replacements)
    {
        var inOrder = replacements.OrderBy(replacement => replacement.Start).ToList();
        if (inOrder.Count == 0 || inOrder.All(replacement => Text[replacement.Start..replacement.End] == replacement.Text)) return null;

        var firstLine = LineOf(inOrder[0].Start);
        var lastLine = inOrder.Max(replacement => LineOf(replacement.End));
        var from = _lineStarts[firstLine - 1];
        var to = lastLine < _lineStarts.Count ? _lineStarts[lastLine] - 1 : Text.Length;

        var changed = new System.Text.StringBuilder();
        var copied = from;
        foreach (var (start, end, text) in inOrder)
        {
            if (start < copied) return null;
            changed.Append(Text, copied, start - copied).Append(text);
            copied = end;
        }

        changed.Append(Text, copied, to - copied);
        return new LocalFix
        {
            RuleId = ruleId, Title = title, Explanation = explanation, File = file,
            StartLine = firstLine, RemoveCount = lastLine - firstLine + 1, NewLines = changed.ToString().Split('\n'),
        };
    }

    /// <summary>A part, and every part inside it, each before what is inside it.</summary>
    public static IEnumerable<BashNode> Within(BashNode part)
    {
        var waiting = new Stack<BashNode>();
        waiting.Push(part);
        while (waiting.Count > 0)
        {
            var next = waiting.Pop();
            yield return next;
            foreach (var inside in Inside(next).Reverse()) waiting.Push(inside);
        }
    }

    /// <summary>The variables one part gives a value: an assignment's, a loop's, read's, printf -v's, or one arithmetic changes.</summary>
    public static IEnumerable<string> GivenBy(BashNode part)
    {
        switch (part)
        {
            case BashAssignment assignment:
                return [assignment.Name];
            case BashFor loop:
                return [loop.Name];
            case BashArithmeticAssign { Target: BashArithmeticName target }:
                return [target.Name];
            case BashStep { Target: BashArithmeticName target }:
                return [target.Name];
            case BashParameter { Operator: "=" or ":=" } parameter:
                return [parameter.Name];
            case BashSimple command:
                return NamedByCommand(command);
            default:
                return [];
        }
    }

    private static readonly Dictionary<string, string> TakesAWord = new(StringComparer.Ordinal)
    {
        // The options of each that are followed by a word of their own, which is no variable.
        ["read"] = "dinNptu", ["mapfile"] = "dnOsuCc", ["readarray"] = "dnOsuCc", ["getopts"] = "",
    };

    private static IEnumerable<string> NamedByCommand(BashSimple command)
    {
        var words = command.Words.Select(word => word.Plain).ToList();
        if (words.Count == 0) yield break;

        // A builtin or command before it changes nothing of what it names.
        var first = words[0] is "builtin" or "command" ? 1 : 0;
        if (first >= words.Count || words[first] is not { } name) yield break;

        switch (name)
        {
            case "read" or "mapfile" or "readarray":
            {
                var named = false;
                for (var index = first + 1; index < words.Count; index++)
                {
                    if (words[index] is { Length: > 1 } option && option[0] == '-')
                    {
                        // read -a marks names its array with the option.
                        if (name == "read" && option[^1] == 'a' && index + 1 < words.Count && words[index + 1] is { } array)
                        {
                            named = true;
                            yield return array;
                            index++;
                        }
                        else if (TakesAWord[name].Contains(option[^1]))
                        {
                            index++;
                        }

                        continue;
                    }

                    if (words[index] is not { } variable) continue;
                    named = true;
                    yield return WithoutItem(variable);
                }

                if (!named) yield return name == "read" ? "REPLY" : "MAPFILE";
                break;
            }

            case "getopts":
                if (first + 2 < words.Count && words[first + 2] is { } option2) yield return option2;
                yield return "OPTARG";
                yield return "OPTIND";
                break;

            case "printf" when first + 2 < words.Count && words[first + 1] == "-v" && words[first + 2] is { } printed:
                yield return WithoutItem(printed);
                break;

            case "local" or "declare" or "typeset" or "export" or "readonly" or "unset":
                foreach (var declared in words.Skip(first + 1).OfType<string>().Where(word => !word.StartsWith('-'))) yield return WithoutItem(declared);

                // unset 'names[2]' names its array in quotes.
                if (name == "unset")
                    foreach (var quoted in command.Words.Skip(first + 1).Where(word => word.Plain is null).Select(BashSyntaxParser.WithoutQuotes).Where(word => word.IndexOf('[') > 0))
                        yield return WithoutItem(quoted);
                break;

            case "let":
                foreach (var worked in command.Words.Skip(first + 1).Select(BashSyntaxParser.WithoutQuotes))
                {
                    var end = worked.TakeWhile(letter => char.IsAsciiLetterOrDigit(letter) || letter == '_').Count();
                    if (end > 0) yield return worked[..end];
                }

                break;
        }
    }

    private static string WithoutItem(string name) => name.IndexOf('[') is var at and > 0 ? name[..at] : name;

    /// <summary>The parts directly inside a part, in the order they are written.</summary>
    public static IEnumerable<BashNode> Inside(BashNode part) => part switch
    {
        BashWord word => word.Parts,
        BashDoubleQuoted quoted => quoted.Parts,
        BashParameter parameter => Some(parameter.Item, parameter.First, parameter.Second, parameter.From, parameter.Count),
        BashSubscript { Worked: { } worked } => [worked],
        BashSubscript subscript => [subscript.Word],
        BashCommandOutput output => output.Body,
        BashProcessFile file => file.Body,
        BashWorkedOut worked => [worked.Value],
        BashArithmeticName name => Some(name.Item),
        BashArithmeticWord word => [word.Word],
        BashArithmeticUnary unary => [unary.Operand],
        BashStep step => [step.Target],
        BashArithmeticBinary binary => [binary.Left, binary.Right],
        BashArithmeticAssign assign => [assign.Target, assign.Value],
        BashArithmeticChoice choice => [choice.Test, choice.Then, choice.Otherwise],
        BashArithmeticUnread unread => unread.Parts,
        BashStatement statement => [statement.Command, .. statement.Redirects],
        BashRedirect redirect => Some(redirect.Target, redirect.Lines),
        BashAssignment assignment => [.. Some(assignment.Item, assignment.Value), .. assignment.Items ?? []],
        BashItem item => Some(item.Key, item.Value),
        BashSimple simple => ((IEnumerable<BashNode>)[.. simple.Assignments, .. simple.Words, .. simple.Declared]).OrderBy(inside => inside.Start),
        BashPipeline pipeline => pipeline.Commands,
        BashAndOr andOr => [andOr.Left, andOr.Right],
        BashIf choice => [.. choice.Branches, .. choice.Otherwise ?? []],
        BashBranch branch => [.. branch.Test, .. branch.Body],
        BashWhile loop => [.. loop.Test, .. loop.Body],
        BashFor loop => [.. loop.Words ?? [], .. loop.Body],
        BashCountedFor loop => [.. Some(loop.First, loop.Test, loop.Step), .. loop.Body],
        BashCase choice => [choice.Subject, .. choice.Choices],
        BashChoice choice => [.. choice.Patterns, .. choice.Body],
        BashGroup group => group.Body,
        BashFunction function => [function.Body],
        BashArithmeticCommand command => [command.Value],
        BashTestCommand command => [command.Test],
        BashPrefixed { Of: { } of } => [of],
        BashTestWord test => [test.Word],
        BashTestNot test => [test.Of],
        BashTestBoth test => [test.Left, test.Right],
        BashTestOne test => [test.Of],
        BashTestTwo test => [test.Left, test.Right],
        _ => [],
    };

    private static IEnumerable<BashNode> Some(params BashNode?[] parts) => parts.OfType<BashNode>();
}
