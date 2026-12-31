using System.Text.RegularExpressions;

namespace FixFinder.Core.Analysis.Frontends;

/// <summary>
/// Whose each variable of a Bash script is. A function's variables are the whole script's unless it makes them with local, and a
/// local is seen by every function it calls, so what a function changes is worked out over all of them. Commands run in a shell of
/// their own - in ( ), in $( ), as part of a pipe, or with &amp; after them - change nothing outside it.
/// </summary>
internal sealed partial class BashNames
{
    /// <summary>The commands whose words name the variables they give a value.</summary>
    private static readonly HashSet<string> Declarers = new(StringComparer.Ordinal) { "local", "declare", "typeset", "export", "readonly" };

    private readonly BashScript _script;
    private readonly Dictionary<BashFunction, Function> _functions = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<string> _numbers = new(StringComparer.Ordinal);
    private readonly HashSet<string> _mayLeave;

    /// <summary>What a function does to variables: those it makes its own, those it changes for everyone, and those it names that are not its own.</summary>
    private sealed record Function(HashSet<string> Own, HashSet<string> ChangedForAll, HashSet<string> Named);

    public BashNames(BashScript script)
    {
        _script = script;
        Every = script.Everything.SelectMany(NamedBy).Concat(script.Given).ToHashSet(StringComparer.Ordinal);
        GivesTheLastOfAPipeItsVariables = script.Everything.OfType<BashSimple>().Any(command => command.Named == "shopt" && command.Words.Any(word => word.Plain == "lastpipe"));

        foreach (var function in script.Everything.OfType<BashFunction>()) _functions[function] = Read(function);
        ChangedByFunctions = _functions.Values.SelectMany(function => function.ChangedForAll).ToHashSet(StringComparer.Ordinal);
        NamedByFunctions = _functions.Values.SelectMany(function => function.Named.Concat(function.ChangedForAll)).ToHashSet(StringComparer.Ordinal);
        foreach (var trapped in script.Everything.OfType<BashSimple>().Where(command => command.Named == "trap" && command.Words.Count > 1)) ReadTrap(BashSyntaxParser.WithoutQuotes(trapped.Words[1]));
        Arrays = ArraysOf(script);
        _mayLeave = LeavingTheScript();

        // After size=width, (( size > 5 )) asks after what width holds, whenever that changes.
        AtAnyTime.UnionWith(script.Everything.OfType<BashAssignment>().Where(given => given.Value is { } value && Every.Contains(BashSyntaxParser.WithoutQuotes(value))).Select(given => given.Name));
        FindNumbers();
    }

    /// <summary>Every variable the script names.</summary>
    public HashSet<string> Every { get; }

    /// <summary>The variables any of the script's functions changes for the whole script.</summary>
    public HashSet<string> ChangedByFunctions { get; }

    /// <summary>
    /// The variables of the script's that any of its functions names. One that is only read counts too: check_marks can leave the script
    /// where it does not like them, so what is known of one is not the same after it is called.
    /// </summary>
    public HashSet<string> NamedByFunctions { get; }

    /// <summary>The variables that may be something else between any two commands: those a trap can change, or read, and those that hold another's name.</summary>
    public HashSet<string> AtAnyTime { get; } = new(StringComparer.Ordinal);

    /// <summary>The variables that hold arrays.</summary>
    public HashSet<string> Arrays { get; }

    /// <summary>shopt -s lastpipe, with which a pipe's last command runs in the script's own shell.</summary>
    public bool GivesTheLastOfAPipeItsVariables { get; }

    /// <summary>Whether everything the script ever gives a variable is a whole number written out or worked out.</summary>
    public bool IsAlwaysANumber(string name) => _numbers.Contains(name);

    /// <summary>Whether every value the script ever gives a variable is true or false, so that running what it holds only asks after it.</summary>
    public bool IsTrueOrFalse(string name)
    {
        var given = _script.Everything.Where(part => BashScript.GivenBy(part).Contains(name)).ToList();
        return given.Count > 0 && given.All(part => part is BashAssignment { Items: null, Item: null, Adds: false, Value: { } value } && BashSyntaxParser.WithoutQuotes(value) is "true" or "false" ||
            part is BashSimple { Named: "local" or "declare" or "typeset" or "readonly" });
    }

    /// <summary>
    /// The variables a function gives a value that are not its own alone: those it makes no local of, and those of its own that another
    /// function names, as one it calls sees them.
    /// </summary>
    public IReadOnlyList<string> SharedBy(BashFunction function)
    {
        var read = _functions[function];
        var elsewhere = _functions.Where(other => !ReferenceEquals(other.Key, function)).SelectMany(other => other.Value.Named);
        return [.. read.ChangedForAll.Union(read.Own.Intersect(elsewhere)).Order(StringComparer.Ordinal)];
    }

    /// <summary>Whether calling a function may leave the script: it, or one it calls, has an exit in it, or a command Axiom does not know.</summary>
    public bool MayLeaveTheScript(string function) => _mayLeave.Contains(function);

    private HashSet<string> LeavingTheScript()
    {
        var called = _functions.Keys.Select(function => (function.Name, Commands: function.Body.Command is BashGroup { ShellOfItsOwn: true } ? [] : InThisShell(function.Body).OfType<BashSimple>().ToList())).ToList();
        var made = called.Select(function => function.Name).ToHashSet(StringComparer.Ordinal);
        var leaving = called.Where(function => function.Commands.Any(command => command.Named is "exit" or "exec" or "kill" || IsFromElsewhere(command, made))).Select(function => function.Name).ToHashSet(StringComparer.Ordinal);
        while (called.Where(function => !leaving.Contains(function.Name) && function.Commands.Any(command => command.Named is { } name && leaving.Contains(name))).Select(function => function.Name).ToList() is { Count: > 0 } more) leaving.UnionWith(more);
        return leaving;
    }

    /// <summary>Whether a command may be a function of another script: one the script does not make, and that is neither Bash's own nor a program Axiom knows.</summary>
    public static bool IsFromElsewhere(BashSimple command, IReadOnlySet<string> made) =>
        command.Words.Count > 0 && (command.Named is not { } name || !name.Contains('/') && !BashCommands.Known.Contains(name) && !made.Contains(name));

    /// <summary>The variables that are a function's own.</summary>
    public IEnumerable<string> OwnOf(BashFunction function) => _functions[function].Own;

    // ---- what one function does ----

    private Function Read(BashFunction function)
    {
        var body = function.Body.Command is BashGroup { ShellOfItsOwn: true } alone ? alone.Body : [function.Body];
        var inside = body.SelectMany(InThisShell).ToList();
        var own = inside.OfType<BashSimple>().Where(command => command.Named is "local" or "declare" or "typeset" && !Options(command).Contains('g'))
            .SelectMany(command => command.Declared.Select(each => each.Name).Concat(command.Words.Skip(1).Select(word => word.Plain).OfType<string>().Where(word => VariableName().IsMatch(word))))
            .ToHashSet(StringComparer.Ordinal);

        // One given a value before it is made local is the script's until then.
        own.RemoveWhere(name => FirstGiven(inside, name) < FirstDeclared(inside, name));

        var changed = function.Body.Command is BashGroup { ShellOfItsOwn: true } ? [] : ChangedIn(inside).Where(name => !own.Contains(name)).ToHashSet(StringComparer.Ordinal);
        if (inside.Any(ChangesAnything)) changed.UnionWith(Every.Where(name => !own.Contains(name)));

        var named = body.SelectMany(BashScript.Within).SelectMany(NamedBy).Where(name => !own.Contains(name)).ToHashSet(StringComparer.Ordinal);
        if (body.SelectMany(BashScript.Within).Any(ReadsAnything)) named.UnionWith(Every);
        return new Function(own, changed, named);
    }

    private static int FirstGiven(IEnumerable<BashNode> inside, string name) =>
        inside.Where(part => part is not BashSimple { Named: { } called } || !Declarers.Contains(called)).Where(part => BashScript.GivenBy(part).Contains(name))
            .Select(part => part.Start).DefaultIfEmpty(int.MaxValue).Min();

    private static int FirstDeclared(IEnumerable<BashNode> inside, string name) =>
        inside.OfType<BashSimple>().Where(command => command.Named is "local" or "declare" or "typeset")
            .Where(command => command.Declared.Any(each => each.Name == name) || command.Words.Any(word => word.Plain == name)).Select(command => command.Start).DefaultIfEmpty(int.MaxValue).Min();

    /// <summary>The letters after - in a command's options.</summary>
    internal static string Options(BashSimple command) =>
        string.Concat(command.Words.Skip(1).Select(word => word.Plain).OfType<string>().TakeWhile(word => word.Length > 1 && word[0] is '-' or '+').Select(word => word[1..]));

    /// <summary>The variables these commands change for the shell they run in.</summary>
    public IEnumerable<string> ChangedIn(IEnumerable<BashStatement> statements)
    {
        var inside = statements.SelectMany(InThisShell).ToList();
        return inside.Any(ChangesAnything) ? Every : ChangedIn(inside);
    }

    private static IEnumerable<string> ChangedIn(IEnumerable<BashNode> inside) => inside.SelectMany(BashScript.GivenBy).Distinct(StringComparer.Ordinal);

    /// <summary>Every variable these commands name, wherever they run.</summary>
    public IEnumerable<string> NamedIn(IEnumerable<BashNode> parts)
    {
        var inside = parts.SelectMany(BashScript.Within).ToList();
        return inside.Any(ReadsAnything) ? Every : inside.SelectMany(NamedBy).Distinct(StringComparer.Ordinal);
    }

    /// <summary>A command and every part of it that runs in the shell it runs in: not a function it makes, nor what is in a shell of its own.</summary>
    public IEnumerable<BashNode> InThisShell(BashNode part)
    {
        var waiting = new Stack<BashNode>();
        waiting.Push(part);
        while (waiting.TryPop(out var next))
        {
            if (next is BashFunction or BashGroup { ShellOfItsOwn: true } or BashCommandOutput or BashProcessFile or BashStatement { Background: true }) continue;
            yield return next;
            var inside = next is BashPipeline { Commands: { Count: > 1 } commands } ? GivesTheLastOfAPipeItsVariables ? [commands[^1]] : [] : BashScript.Inside(next);
            foreach (var each in inside.Reverse()) waiting.Push(each);
        }
    }

    /// <summary>The variables one part of a script names, to read them or to change them.</summary>
    private static IEnumerable<string> NamedBy(BashNode part) => part switch
    {
        BashParameter parameter => [parameter.Name],
        BashArithmeticName name => [name.Name],
        _ => BashScript.GivenBy(part),
    };

    // ---- commands that reach any variable ----

    /// <summary>Whether a command may give any variable a value: eval, a script read in, or a name worked out as the script runs.</summary>
    private static bool ChangesAnything(BashNode part) => part is BashSimple command && command.Named switch
    {
        "eval" or "source" or "." => true,
        "read" or "mapfile" or "readarray" or "unset" or "export" or "readonly" or "getopts" or "let" => command.Words.Skip(1).Any(IsNamedAsItRuns),

        // local -n total=$1 makes total another name for whatever variable $1 names.
        "local" or "declare" or "typeset" => Options(command).Contains('n') || command.Words.Skip(1).Any(IsNamedAsItRuns),
        "printf" => command.Words is [_, { Plain: "-v" }, { Plain: null }, ..],
        _ => false,
    };

    private static bool IsNamedAsItRuns(BashWord word) => word.Plain is null && BashScript.Within(word).Any(part => part is BashParameter or BashCommandOutput);

    /// <summary>Whether a part of a script may read any variable: ${!name}, or text run as code.</summary>
    private static bool ReadsAnything(BashNode part) => part switch
    {
        BashParameter { Asked: BashAsked.Indirect, Item: null } or BashParameter { Asked: BashAsked.NamesStarting } => true,
        BashSimple { Named: "eval" or "source" or "." or "envsubst" } => true,
        BashSimple { Named: "local" or "declare" or "typeset" } command => Options(command).IndexOfAny(['n', 'x', 'p']) >= 0,
        BashSimple { Named: "export" } => true,
        BashSimple { Named: "set" } command => Options(command).Contains('a'),
        _ => false,
    };

    /// <summary>trap 'rm "$folder"' EXIT, and trap clean_up EXIT.</summary>
    private void ReadTrap(string text)
    {
        if (BashScript.Read(text) is not { } code)
        {
            AtAnyTime.UnionWith(VariableNames().Matches(text).Select(found => found.Value));
            return;
        }

        AtAnyTime.UnionWith(NamedIn(code.Statements));
        foreach (var called in code.Everything.OfType<BashSimple>().Select(command => command.Named).OfType<string>())
            foreach (var function in _functions.Where(each => each.Key.Name == called)) AtAnyTime.UnionWith(function.Value.ChangedForAll);
    }

    // ---- what the variables hold ----

    private static HashSet<string> ArraysOf(BashScript script)
    {
        var arrays = script.Everything.OfType<BashAssignment>().Where(given => given.Items is not null || given.Item is not null).Select(given => given.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var command in script.Everything.OfType<BashSimple>())
        {
            if (command.Named is "local" or "declare" or "typeset" or "readonly" && Options(command).IndexOfAny(['a', 'A']) >= 0)
                arrays.UnionWith(command.Declared.Select(each => each.Name).Concat(command.Words.Skip(1).Select(word => word.Plain).OfType<string>().Where(word => VariableName().IsMatch(word))));
            else if (command.Named is "mapfile" or "readarray" || command.Named == "read" && Options(command).Contains('a'))
                arrays.UnionWith(BashScript.GivenBy(command));
        }

        foreach (var target in script.Everything.OfType<BashArithmeticAssign>().Select(given => given.Target).Concat(script.Everything.OfType<BashStep>().Select(step => step.Target)))
            if (target is BashArithmeticName { Item: not null } item) arrays.Add(item.Name);
        return arrays;
    }

    /// <summary>
    /// Finds the variables that only ever hold whole numbers: every value the script gives one is a number written out, or arithmetic,
    /// and nothing else - read, a loop over words, code Axiom does not see - gives it any.
    /// </summary>
    private void FindNumbers()
    {
        if (_script.Everything.Any(ChangesAnything)) return;

        var otherwise = new HashSet<string>(Arrays, StringComparer.Ordinal);
        var workedOut = new HashSet<string>(StringComparer.Ordinal);
        foreach (var part in _script.Everything)
        {
            switch (part)
            {
                case BashAssignment given:
                    (IsANumber(given) ? workedOut : otherwise).Add(given.Name);
                    break;
                case BashArithmeticAssign { Target: BashArithmeticName target }:
                    workedOut.Add(target.Name);
                    break;
                case BashStep { Target: BashArithmeticName target }:
                    workedOut.Add(target.Name);
                    break;
                case BashFor loop:
                    (loop.Words is { Count: > 0 } words && words.All(word => BashReader.WholeNumberIn(word) is not null || BashReader.NumbersBetween(word) is not null) ? workedOut : otherwise).Add(loop.Name);
                    break;
                case BashParameter { Operator: "=" or ":=" } parameter:
                    otherwise.Add(parameter.Name);
                    break;

                // local count, with no value, makes it empty; export count changes nothing of it.
                case BashSimple { Named: "local" or "declare" or "typeset" } command:
                    otherwise.UnionWith(command.Words.Skip(1).Select(word => word.Plain).OfType<string>());
                    break;
                case BashSimple { Named: "let" } command:
                    workedOut.UnionWith(BashScript.GivenBy(command));
                    break;
                case BashSimple { Named: not ("export" or "readonly") } command:
                    otherwise.UnionWith(BashScript.GivenBy(command));
                    break;
            }
        }

        _numbers.UnionWith(workedOut.Except(otherwise));
    }

    private static bool IsANumber(BashAssignment given) =>
        given is { Items: null, Item: null, Adds: false, Value: { } value } && (BashReader.WholeNumberIn(value) is not null || value.Parts is [BashWorkedOut] or [BashDoubleQuoted { Parts: [BashWorkedOut] }] ||
            value.Parts is [BashParameter { Asked: BashAsked.Length }] or [BashDoubleQuoted { Parts: [BashParameter { Asked: BashAsked.Length }] }]);

    [GeneratedRegex(@"^[A-Za-z_]\w*$", RegexOptions.CultureInvariant)]
    private static partial Regex VariableName();

    [GeneratedRegex(@"[A-Za-z_]\w*", RegexOptions.CultureInvariant)]
    private static partial Regex VariableNames();
}
