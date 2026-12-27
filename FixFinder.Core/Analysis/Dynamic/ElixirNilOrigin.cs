using System.Text.RegularExpressions;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Parsing;

namespace FixFinder.Core.Analysis.Dynamic;

/// <summary>
/// The root cause of an Elixir program stopping on nil: the variable that held it, the line that gave it nil, and - when one
/// of the program's own functions gave it - the line that function gave it back on, and what the documentation says of a
/// library call there that gives nil, such as Enum.find when no item passes its test.
/// </summary>
/// <remarks>
/// Elixir names nil in five errors, each read with the line as written to find what held it: BadMapError for member.name or
/// Map.get(member, ...) given nil, ArithmeticError for age + 1, FunctionClauseError listing nil among the arguments it was
/// given, Protocol.UndefinedError for Enum given nil, and ArgumentError for "Hello " &lt;&gt; name. Only one name on the line
/// may fit, or nothing is said. An Elixir function gives back its last line, and has no return, so the copy prints at that
/// line - when it is a value alone - and a name bound inside an if or a case is that block's own, so only the lines binding
/// it in the function's own body are read as setting it. <see cref="BraceMissingValue"/> then runs a copy of the program that
/// prints where its nil could have come from; Elixir's blocks end with end, which the dialect tells it.
/// </remarks>
public static partial class ElixirNilOrigin
{
    private static readonly ElixirDialect Elixir = new();

    /// <summary>How this language is written, for a copy of a program in it that prints what each condition around a line read.</summary>
    internal static BraceDialect Dialect => Elixir;

    /// <summary>A lower-case name not after a ., an @ or a :, so not a field, a module attribute or an atom.</summary>
    private const string Name = @"(?<![\w.@:?])(?<name>[a-z_]\w*)";

    /// <summary>
    /// Runs a copy of the program with the places the nil could have come from marked, and says where it came from - or null
    /// when the line does not show what held it, or the copy does not stop the same way.
    /// </summary>
    /// <param name="calledFrom">The line of the same file the function it stopped in was called from, when Elixir's trace says so.</param>
    public static Task<BraceTraced?> TraceAsync(string program, string file, string? typed, ParsedError error, int crashLine, int? calledFrom,
        CancellationToken cancellationToken)
    {
        if (SourceFile.Read(file) is not { } source || source.Line(crashLine) is not { } line) return Task.FromResult<BraceTraced?>(null);
        if (Read(error.ExceptionType, error.Message, error.RawText, line) is not var (doing, name, calledFunction)) return Task.FromResult<BraceTraced?>(null);

        return BraceMissingValue.TraceAsync(Elixir, program, source, typed, crashLine, calledFrom, doing, "nil", name, calledFunction,
            copy => copy.LanguageId == "elixir" && copy.ExceptionType == error.ExceptionType && copy.Message == error.Message, cancellationToken);
    }

    /// <summary>The change that makes the line it stopped on run only when the variable is not nil - or null for a line no such change suits.</summary>
    public static LocalFix? GuardFor(RootCause cause, SourceFile source, string doing) =>
        BraceMissingValue.GuardFor(Elixir, "elixir-nil-guard", cause, source, doing);

    /// <summary>
    /// What the line did with nil, and what held it - a variable, or a function of the program whose result was used straight
    /// away, as in Team.find_member(members, "Grace").name - read from Elixir's error and the line as written. Null when the
    /// error is not one that says nil, or when no one name - or more than one - on the line fits it.
    /// </summary>
    /// <param name="type">The exception's type: BadMapError.</param>
    /// <param name="message">Its message: expected a map, got: - with what it was given after the colon, when the parser could read it.</param>
    /// <param name="rawText">All Elixir printed for it, in which the nil may be on a line of its own.</param>
    /// <param name="line">The line it stopped on, as written.</param>
    public static (string Doing, string? Name, string? CalledFunction)? Read(string? type, string? message, string rawText, string line) => type switch
    {
        "BadMapError" when message?.StartsWith("expected a map, got:", StringComparison.Ordinal) == true && NilAlone(rawText) => MapGivenNil(line),
        "ArithmeticError" when message is not null && Arithmetic().Match(message) is { Success: true } sum => ArithmeticOnNil(sum, line),
        "FunctionClauseError" when message is not null && NoClause().Match(message) is { Success: true } clause && OnlyNilArgument(rawText) is { } position =>
            PassedNil(clause.Groups["function"].Value, position, line),
        "Protocol.UndefinedError" when message?.StartsWith("protocol Enumerable not implemented for", StringComparison.Ordinal) == true && NilAlone(rawText) =>
            EnumGivenNil(line),
        "ArgumentError" when message?.EndsWith("expected a binary but got: nil", StringComparison.Ordinal) == true => JoinedNil(line),
        _ => null,
    };

    /// <summary>
    /// What to do about a BadMapError on nil, in the names of the line it stopped on: check the one name it reads from - or
    /// each, when it reads from more than one and Elixir does not say which held nil - and find where it was given nil. Null
    /// when the error is not a map given nil, or when the line reads a map some other way - a module attribute, a call's
    /// result read on, a map update, a Map function given more than one map - so no name is put forward that may not be the one.
    /// </summary>
    /// <param name="type">The exception's type: BadMapError.</param>
    /// <param name="message">Its message: expected a map, got: - with what it was given after the colon, when the parser could read it.</param>
    /// <param name="rawText">All Elixir printed for it, in which the nil is on a line of its own.</param>
    /// <param name="line">The line it stopped on, as written.</param>
    /// <param name="lineNumber">That line's number, which the fix names.</param>
    public static string? FixInTheLinesNames(string? type, string? message, string rawText, string line, int lineNumber)
    {
        if (type != "BadMapError" || message?.StartsWith("expected a map, got:", StringComparison.Ordinal) != true || !NilAlone(rawText)) return null;

        var chains = ReadChain().Matches(line).ToList();
        var mapCalls = MapCall().Matches(line).ToList();
        var resultReads = ResultFieldRead().Matches(line).ToList();

        var everyFieldRead = FieldAccess().Matches(line).Count(access => !char.IsUpper(access.Groups["before"].Value[0]));
        var followed = chains.Sum(chain => chain.Groups["field"].Captures.Count) + resultReads.Count;
        if (everyFieldRead != followed || AnyMapCall().Count(line) != mapCalls.Count || OtherMapUse().IsMatch(line)) return null;

        var readFrom = chains.SelectMany(ReadsAlong)
            .Concat(mapCalls.Select(call => new MapRead($"`{call.Groups["name"].Value}`", call.Groups["name"].Value, null, $"passes it to `Map.{call.Groups["function"].Value}`")))
            .Concat(resultReads.Select(read => new MapRead($"what `{Called(read)}` gave back", null, Called(read), $"reads `{read.Groups["field"].Value}` from it")))
            .Where(read => read.Name is not ("nil" or "true" or "false"))
            .DistinctBy(read => read.Held)
            .ToList();

        const string MapGetsDefault = "Map.get, for one, gives nil for a key the map does not have, unless it is given a third argument to give back instead.";

        return readFrom switch
        {
            [] => null,
            [{ Name: { } name } only] =>
                $"Check `{name}` is not nil before line {lineNumber} {only.Doing} - `if !is_nil({name}) do ... end` - or find where `{name}` was " +
                $"given nil and give it a map there. {MapGetsDefault}",
            [{ Called: "Map.get" or "Keyword.get" } only] =>
                $"Check {only.Held} is not nil before line {lineNumber} {only.Doing}, or give `{only.Called}` a third argument, which it gives " +
                "back in place of nil when the key is not there.",
            [var only] =>
                $"Check {only.Held} is not nil before line {lineNumber} {only.Doing}, or find why `{only.Called}` gave back nil.",
            _ =>
                $"Line {lineNumber} reads from {JoinedWithAnd(readFrom.Select(read => read.Held).ToList())} - Elixir says a map was needed and it was " +
                "given nil, not which of these held it. Check each is not nil before it is read from, or find where it was given nil and give " +
                $"it a map there. {MapGetsDefault}",
        };
    }

    /// <summary>
    /// Each map a chain of reads reads from, in order: member.address.city reads address from member, then city from
    /// member.address - either of which could be the nil.
    /// </summary>
    private static IEnumerable<MapRead> ReadsAlong(Match chain)
    {
        var readSoFar = chain.Groups["name"].Value;

        foreach (Capture field in chain.Groups["field"].Captures)
        {
            yield return new MapRead($"`{readSoFar}`", readSoFar, null, $"reads `{field.Value}` from it");
            readSoFar = $"{readSoFar}.{field.Value}";
        }
    }

    /// <summary>One way the line reads a map: what is read from, said as the fix says it; the name, or the call whose result it is; and what the line does with it.</summary>
    private sealed record MapRead(string Held, string? Name, string? Called, string Doing);

    /// <summary>The call whose result a field was read from, with its module when the line names one: find_member, or Map.get.</summary>
    private static string Called(Match resultRead) =>
        resultRead.Groups["module"].Success ? $"{resultRead.Groups["module"].Value}.{resultRead.Groups["function"].Value}" : resultRead.Groups["function"].Value;

    /// <summary>`a` and `b`, or `a`, `b` and `c`.</summary>
    private static string JoinedWithAnd(IReadOnlyList<string> items) =>
        items.Count == 1 ? items[0] : $"{string.Join(", ", items.Take(items.Count - 1))} and {items[^1]}";

    /// <summary>Whether a line of what Elixir printed is nil alone: BadMapError and Protocol.UndefinedError put the value under the message.</summary>
    private static bool NilAlone(string rawText) => rawText.Split('\n').Any(printed => printed.Trim() == "nil");

    /// <summary>member.name, or Map.get(member, :name): the name the map was read from, or the call of the program's whose result it was.</summary>
    private static (string, string?, string?)? MapGivenNil(string line)
    {
        var fields = FieldRead().Matches(line).Select(read => (Doing: $"reads `{read.Groups["field"].Value}` from {{0}}", Name: (string?)read.Groups["name"].Value, Called: (string?)null));
        var mapCalls = MapCall().Matches(line).Select(call => (Doing: $"passes {{0}} to `Map.{call.Groups["function"].Value}`", Name: (string?)call.Groups["name"].Value, Called: (string?)null));
        var results = ResultFieldRead().Matches(line).Select(read => (Doing: $"reads `{read.Groups["field"].Value}` from {{0}}", Name: (string?)null, Called: (string?)read.Groups["function"].Value));

        return OnlyOne(fields.Concat(mapCalls).Concat(results));
    }

    /// <summary>age + 1, or 10 - mark: the name on the side the message says was nil.</summary>
    private static (string, string?, string?)? ArithmeticOnNil(Match sum, string line)
    {
        var (left, operation, right) = (sum.Groups["left"].Value, sum.Groups["operation"].Value, sum.Groups["right"].Value);
        if ((left == "nil") == (right == "nil")) return null;

        var escaped = Regex.Escape(operation);
        var operand = left == "nil"
            ? new Regex($@"{Name}\s*{escaped}(?![{escaped}=>])")
            : new Regex($@"(?<![{escaped}<-]){escaped}\s*(?<name>[a-z_]\w*)(?![\w.(?!])");

        return OnlyOne(operand.Matches(line).Select(match => (Doing: $"uses {{0}} in a `{operation}`", Name: (string?)match.Groups["name"].Value, Called: (string?)null)));
    }

    /// <summary>String.upcase(grade), or grade |> String.upcase(): the argument in the place nil was given.</summary>
    private static (string, string?, string?)? PassedNil(string function, int position, string line)
    {
        var called = Regex.Escape(function);
        var candidates = new List<(string Doing, string? Name, string? Called)>();
        var doing = $"passes {{0}} to `{function}`";

        foreach (Match call in new Regex($@"(?<![\w.]){called}\s*\(").Matches(line))
        {
            if (Arguments(line, call.Index + call.Length - 1) is not { } arguments) continue;

            // A call at the end of a pipe is given what the pipe brings as its first argument.
            var piped = Regex.Match(line[..call.Index], $@"{Name}\s*\|>\s*$");
            List<string> given = piped.Success ? [piped.Groups["name"].Value, .. arguments] : arguments;
            if (position > given.Count) continue;

            var argument = given[position - 1].Trim();
            if (Regex.IsMatch(argument, @"^[a-z_]\w*$")) candidates.Add((doing, argument, null));
            else if (OwnCall().Match(argument) is { Success: true } inner) candidates.Add((doing, null, inner.Groups["function"].Value));
        }

        return OnlyOne(candidates);
    }

    /// <summary>Enum.map(names, ...), names |> Enum.map(...) or for name &lt;- names: what Enum was given.</summary>
    private static (string, string?, string?)? EnumGivenNil(string line)
    {
        var given = EnumCall().Matches(line).Select(call => (Doing: $"passes {{0}} to `Enum.{call.Groups["function"].Value}`", Name: (string?)call.Groups["name"].Value, Called: (string?)null))
            .Concat(EnumPiped().Matches(line).Select(call => (Doing: $"passes {{0}} to `Enum.{call.Groups["function"].Value}`", Name: (string?)call.Groups["name"].Value, Called: (string?)null)))
            .Concat(ForEach().Matches(line).Select(each => (Doing: "goes through {0} with `for`", Name: (string?)each.Groups["name"].Value, Called: (string?)null)));

        return OnlyOne(given);
    }

    /// <summary>"Hello " &lt;&gt; name: the one name joined with &lt;&gt;.</summary>
    private static (string, string?, string?)? JoinedNil(string line) =>
        OnlyOne(JoinedName().Matches(line)
            .Select(joined => joined.Groups["before"].Success ? joined.Groups["before"].Value : joined.Groups["after"].Value)
            .Select(name => (Doing: "joins {0} to text with `<>`", Name: (string?)name, Called: (string?)null)));

    /// <summary>The one name that fits, or null when none does or more than one do - the line then does not say which held nil.</summary>
    private static (string, string?, string?)? OnlyOne(IEnumerable<(string Doing, string? Name, string? Called)> candidates)
    {
        var distinct = candidates.Where(candidate => candidate.Name is null or not ("nil" or "true" or "false")).DistinctBy(candidate => (candidate.Name, candidate.Called)).ToList();
        return distinct is [var only] ? (only.Doing, only.Name, only.Called) : null;
    }

    /// <summary>The arguments of the call whose ( is at <paramref name="open"/>, split at the commas between them - or null when it does not close on the line.</summary>
    private static List<string>? Arguments(string line, int open)
    {
        var arguments = new List<string>();
        var depth = 0;
        var start = open + 1;

        for (var index = open; index < line.Length; index++)
        {
            switch (line[index])
            {
                case '(' or '[' or '{':
                    depth++;
                    break;
                case ')' or ']' or '}':
                    depth--;
                    if (depth == 0)
                    {
                        var last = line[start..index];
                        if (last.Trim().Length > 0 || arguments.Count > 0) arguments.Add(last);
                        return arguments;
                    }

                    break;
                case ',' when depth == 1:
                    arguments.Add(line[start..index]);
                    start = index + 1;
                    break;
                case '"':
                    var closing = line.IndexOf('"', index + 1);
                    if (closing < 0) return null;
                    index = closing;
                    break;
            }
        }

        return null;
    }

    /// <summary>The place of the one argument printed as nil under "The following arguments were given": # 1, then nil.</summary>
    private static int? OnlyNilArgument(string rawText)
    {
        var printed = rawText.Split('\n').Select(each => each.Trim()).ToList();
        var nilAt = new List<int>();

        for (var index = 0; index < printed.Count; index++)
        {
            if (ArgumentNumber().Match(printed[index]) is not { Success: true } number) continue;
            var value = printed.Skip(index + 1).FirstOrDefault(each => each.Length > 0);
            if (value == "nil") nilAt.Add(int.Parse(number.Groups["number"].Value));
        }

        return nilAt is [var only] ? only : null;
    }

    [GeneratedRegex(@"^bad argument in arithmetic expression: (?<left>.+?) (?<operation>[-+*/]) (?<right>.+)$")]
    private static partial Regex Arithmetic();

    [GeneratedRegex(@"^no function clause matching in (?<function>[\w.]+[?!]?)/\d+$")]
    private static partial Regex NoClause();

    [GeneratedRegex(@"^#\s*(?<number>\d+)$")]
    private static partial Regex ArgumentNumber();

    /// <summary>member.name - not member.name(), a call, nor member.address.city, whose nil could be either map.</summary>
    [GeneratedRegex(@"(?<![\w.@:?])(?<name>[a-z_]\w*)\s*\.\s*(?<field>[a-z_]\w*)(?![\w?!(])(?!\s*\.\s*[a-z_])")]
    private static partial Regex FieldRead();

    /// <summary>member.name, or member.address.city - each field read in turn - but not member.name(), a call.</summary>
    [GeneratedRegex(@"(?<![\w.@:?])(?<name>[a-z_]\w*)(?:\s*\.\s*(?<field>[a-z_]\w*)(?![\w?!(]))+")]
    private static partial Regex ReadChain();

    [GeneratedRegex(@"(?<![\w.])Map\.(?<function>[a-z_]\w*!?)\(\s*(?<name>[a-z_]\w*)\s*[,)]")]
    private static partial Regex MapCall();

    /// <summary>find_member(members, "Grace").name, or Team.find_member(...).name.</summary>
    [GeneratedRegex(@"(?<![\w.])(?:(?<module>[A-Z][\w.]*)\.)?(?<function>[a-z_]\w*[?!]?)\s*\((?:[^()]|\([^()]*\))*\)\s*\.\s*(?<field>[a-z_]\w*)(?![\w?!(])(?!\s*\.\s*[a-z_])")]
    private static partial Regex ResultFieldRead();

    /// <summary>
    /// Every field read on the line - member.name, member.address.city's two, @config.name, &amp;1.name, a call's result's or a
    /// [key]'s - with what is before its dot, so that a module's function written without brackets, IO.puts value, is told apart.
    /// </summary>
    [GeneratedRegex(@"(?<=(?<before>\b[A-Za-z_][\w?!]*|&\d+|[)\]}])\s*)\.\s*[a-z_]\w*(?![\w?!(])")]
    private static partial Regex FieldAccess();

    [GeneratedRegex(@"(?<![\w.])Map\.[a-z_]\w*[?!]?\s*\(")]
    private static partial Regex AnyMapCall();

    /// <summary>What else reads a map, or may be given more than one: map_size, put_in and its kind, :maps, Map.merge, a map update %{map | key: value}.</summary>
    [GeneratedRegex(@"(?<![\w.])(?:map_size|is_map_key|put_in|update_in|get_in|get_and_update_in|pop_in|struct!?)\s*\(|:maps\.|(?<![\w.])Map\.(?:merge|equal\?|intersect|from_struct|split)\b|%[\w.]*\{[^{}]*?(?<!\|)\|(?![|>])")]
    private static partial Regex OtherMapUse();

    [GeneratedRegex(@"^(?:[A-Z][\w.]*\.)?(?<function>[a-z_]\w*[?!]?)\s*\(.*\)$")]
    private static partial Regex OwnCall();

    [GeneratedRegex(@"(?<![\w.])Enum\.(?<function>[a-z_]\w*[?!]?)\(\s*(?<name>[a-z_]\w*)\s*[,)]")]
    private static partial Regex EnumCall();

    [GeneratedRegex(@"(?<![\w.@:?])(?<name>[a-z_]\w*)\s*\|>\s*Enum\.(?<function>[a-z_]\w*[?!]?)\(")]
    private static partial Regex EnumPiped();

    [GeneratedRegex(@"\bfor\s+[^<]*?<-\s*(?<name>[a-z_]\w*)\s*(?:,|do\b)")]
    private static partial Regex ForEach();

    [GeneratedRegex(@"(?<![\w.@:?])(?<before>[a-z_]\w*)\s*<>|<>\s*(?<after>[a-z_]\w*)(?![\w.(?!])")]
    private static partial Regex JoinedName();

    /// <summary>
    /// How Elixir writes what following a nil needs: its functions, what binds a name, a line printed to standard error, a
    /// function giving back its last line - and that its blocks end with end: a function's runs from def to the end that
    /// closes it, counting each do and fn as opening one.
    /// </summary>
    private sealed partial class ElixirDialect : BraceDialect
    {
        /// <summary>fn, whose body is a function of its own.</summary>
        [GeneratedRegex(@"(?<![\w.:])fn\b")]
        private static partial Regex Fn();

        public override bool OpensAFunctionBody(string before) => Fn().IsMatch(before);

        /// <summary>def name(...) do or defp name(...) do, with a when after the brackets or not - not def name(...), do: value, which has no end.</summary>
        [GeneratedRegex(@"^\s*defp?\s+(?<name>[a-z_]\w*[?!]?)\s*(?:\((?<parameters>.*?)\))?\s*(?:when\b.*)?\s(?<do>do)\s*$")]
        private static partial Regex FunctionHeader();

        /// <summary>A do that opens a block - not do:, the keyword of a block written on one line, nor :do.</summary>
        [GeneratedRegex(@"(?<![\w.:])do\b(?!:)")]
        private static partial Regex Do();

        [GeneratedRegex(@"(?<![\w.:])end\b(?!:)")]
        private static partial Regex End();

        /// <summary>A block's first line or one that goes on with it, and a line that binds a name, which the lines after it use.</summary>
        [GeneratedRegex(@"^\s*(?:if|unless|else|case|cond|with|for|try|rescue|catch|after|receive|end|def|defp|defmodule|fn|do|when|quote)\b|^\s*[a-z_]\w*\s*=(?![=~>])")]
        private static partial Regex NotToSkip();

        /// <summary>A line that binds a name and holds nothing else - not a block's line.</summary>
        [GeneratedRegex(@"^(?!\s*(?:if|unless|else|case|cond|with|for|try|end|def|defp|defmodule|fn)\b)\s*(?<name>[a-z_]\w*)\s*=(?![=~>])\s*\S.*$")]
        private static partial Regex SetsAny();

        [GeneratedRegex(@"^\s*if\b")]
        private static partial Regex IfWord();

        /// <summary>Elixir has no else if and no while: cond and recursion do their work.</summary>
        [GeneratedRegex(@"(?!)")]
        private static partial Regex Never();

        /// <summary>A line after which another statement can start: one ending on a value, a do or a clause's arrow - not on and, or, when, not or in.</summary>
        [GeneratedRegex(@"^(?!.*(?<![\w.:])(?:and|or|not|in|when)$).*(?:[\w)\]}""'?!]|->)$")]
        private static partial Regex StatementEnd();

        /// <summary>A name given a function: name = fn ... or name = &amp;String.upcase/1.</summary>
        [GeneratedRegex(@"(?<![=!<>])=(?![=~>])\s*(?:fn\b|&)")]
        private static partial Regex FunctionGiven();

        /// <summary>A line that is not a value alone: a block's line that goes on with it, or one that goes on from the line above.</summary>
        [GeneratedRegex(@"^\s*(?:else|rescue|catch|after|do|when|\|>|[-+*/<>=&|.,])")]
        private static partial Regex GoesOnWithItsBlock();

        [GeneratedRegex(@"^Enum\.find\(")]
        private static partial Regex Found();

        [GeneratedRegex(@"^Enum\.find_value\(")]
        private static partial Regex FoundValue();

        [GeneratedRegex(@"^(?<module>Map|Keyword)\.get\(")]
        private static partial Regex Got();

        [GeneratedRegex(@"^List\.(?<end>first|last)\(")]
        private static partial Regex ListEnd();

        [GeneratedRegex(@"^Enum\.at\(")]
        private static partial Regex At();

        [GeneratedRegex(@"^Regex\.run\(")]
        private static partial Regex RegexRun();

        [GeneratedRegex(@"^(?<map>[a-z_]\w*)\[(?<key>.+)\]$")]
        private static partial Regex Indexed();

        public override string ErrorName => "error";

        public override Regex SetsAnyName => SetsAny();

        public override IReadOnlyList<string> MissingWords { get; } = ["nil"];

        public override string SomethingThere => "a value";

        /// <summary>None to say: an Elixir function gives back its last line, whatever that gave.</summary>
        public override string? ReachingTheEndGives => null;

        public override bool StatementsEndInSemicolons => false;

        public override Regex NotAStatementToSkip => NotToSkip();

        /// <summary>Elixir's comments start with #, as Python's do, and its text is in quotes - a heredoc in three, as Python's.</summary>
        public override Syntax Syntax => Syntax.Python;

        public override Regex IfLine => IfWord();

        public override Regex ElseIfLine => Never();

        public override Regex WhileLine => Never();

        public override bool BlocksEndWithAWord => true;

        public override bool SetsLeaveTheirBlock => false;

        /// <summary>else, rescue, catch and after, and a clause of a case, a cond or a fn written on lines of its own: each begins a branch whose names are its own.</summary>
        public override bool StartsAnotherBranch(string masked) => AnotherBranch().IsMatch(masked) || IsAClause(masked);

        [GeneratedRegex(@"^\s*(?:else|rescue|catch|after)\b")]
        private static partial Regex AnotherBranch();

        public override bool SaysWhatALastLinesLibraryCallGives => true;

        public override int? BlockEnd(IReadOnlyList<string> masked, int start) => BlockEndCounted(masked, start);

        public override int BlocksOpened(string masked) => Do().Matches(masked).Count + Fn().Matches(masked).Count - End().Matches(masked).Count;

        public override bool EndsAStatement(string code) => StatementEnd().IsMatch(code.TrimEnd());

        /// <summary>An if line opens its block unless it ends it too, or writes it on one line: if ready, do: go.</summary>
        public override bool OpensABlock(string code) => BlocksOpened(code) > 0;

        public override int? BodyStartsAfter(string masked) =>
            FunctionHeader().Match(masked) is { Success: true } header ? header.Groups["do"].Index + header.Groups["do"].Length : null;

        /// <summary>After a ;, as nothing else may follow do on its line. The print ends with its own.</summary>
        public override string OpeningStatement(string statement) => "; " + statement;

        /// <summary>A block in brackets, (print; value), whose value is its last expression's.</summary>
        public override string WrappedReturn(string print, string returned) => $"({print} {returned})";

        public override string GuardOpening(string name) => $"if !is_nil({name}) do";

        public override string GuardClosing => "end";

        /// <summary>In double quotes, with \# so Elixir puts nothing in for #{...}.</summary>
        public override string Quoted(string text) =>
            "\"" + text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal).Replace("#", "\\#", StringComparison.Ordinal) + "\"";

        public override string Joining => " <> ";

        public override bool GivesAFunction(string masked) => FunctionGiven().IsMatch(masked);

        /// <summary>A def or defp ending on do: its last line is what it gives back.</summary>
        public override bool GivesBackItsLastLine(string maskedHeader) => FunctionHeader().IsMatch(maskedHeader);

        /// <summary>
        /// A value alone: not end, nor a line that opens or ends a block, nor a clause - pattern -&gt; value - of a case or a
        /// fn, nor one going on from the line above.
        /// </summary>
        public override bool LastLineGivesBack(string maskedLine) =>
            BlocksOpened(maskedLine) == 0 && !EndFirst().IsMatch(maskedLine) && !GoesOnWithItsBlock().IsMatch(maskedLine) && !IsAClause(maskedLine);

        /// <summary>A line starting with end - not one whose fn ... end closes on it, as in Enum.find(list, fn x -&gt; x &gt; 5 end).</summary>
        [GeneratedRegex(@"^\s*end\b")]
        private static partial Regex EndFirst();

        /// <summary>A Module.name( call as well as a name( one: Elixir calls another module's function with its module's name before it.</summary>
        public override Regex CallTo(string name, bool onAnObject) =>
            new($@"(?:(?<=[A-Z][\w.]*\.)|(?<![\w.$])){Regex.Escape(name)}\s*\(");

        public override IEnumerable<BraceFunction> Functions(IReadOnlyList<string> masked)
        {
            for (var index = 0; index < masked.Count; index++)
            {
                if (FunctionHeader().Match(masked[index]) is not { Success: true } header) continue;
                if (BlockEndCounted(masked, index) is not { } end) continue;
                yield return new BraceFunction(header.Groups["name"].Value, index + 1, end + 1, Parameters(header.Groups["parameters"].Value));
            }
        }

        /// <summary>The line the block opened on the given line closes on: each do and fn opens one and each end closes one, counted on the blanked lines.</summary>
        private int? BlockEndCounted(IReadOnlyList<string> masked, int start)
        {
            var depth = 0;
            for (var index = start; index < masked.Count; index++)
            {
                depth += Do().Matches(masked[index]).Count + Fn().Matches(masked[index]).Count;
                foreach (Match _ in End().Matches(masked[index]))
                {
                    depth--;
                    if (depth == 0) return index;
                }
            }

            return null;
        }

        /// <summary>A clause, pattern -&gt; value: an arrow outside any brackets, with no fn before it on the line.</summary>
        private bool IsAClause(string masked)
        {
            var depth = 0;
            for (var index = 0; index + 1 < masked.Length; index++)
            {
                if (masked[index] is '(' or '[' or '{') depth++;
                else if (masked[index] is ')' or ']' or '}') depth--;
                else if (depth == 0 && masked[index] == '-' && masked[index + 1] == '>') return !Fn().IsMatch(masked[..index]);
            }

            return false;
        }

        /// <summary>name = ... - with what it gives as "right".</summary>
        public override Regex Sets(string name) => new($@"^\s*{Regex.Escape(name)}\s*=(?![=~>])\s*(?<right>.*\S)\s*$");

        /// <summary>Ended with a ;, so what follows on the line is a statement of its own.</summary>
        public override string Print(string expression) => $"IO.puts(:stderr, {expression});";

        public override string MissingOrValue(string name) => $"(if is_nil({name}), do: \"nil\", else: \"value\")";

        /// <summary>The value as Elixir's inspect writes it: "Dune", [40, 55], %{name: "Ada", age: 36}.</summary>
        public override string Shown(string type, string name) => $"inspect({name})";

        /// <summary>
        /// Enum.find, Enum.find_value, Map.get, Keyword.get, List.first, List.last, Enum.at, Regex.run, and a map the file
        /// builds read with [key] - the last call of a pipe, or the whole line. Each gives nil when Elixir's documentation says
        /// it does: Enum.find when no item passes its test, Map.get for a key the map does not have, and so on; seen so with
        /// Elixir 1.20.4.
        /// </summary>
        public override Documented? Library(string right, BraceCode code)
        {
            var lastCall = right.LastIndexOf("|>", StringComparison.Ordinal) is var pipe and >= 0 ? right[(pipe + 2)..].Trim() : right;

            if (Found().IsMatch(lastCall))
                return new Documented("Enum.find gives back nil when no item passes its test, unless it is given a default.", "Decide what the program should do when no item passes the test, and {check}.");
            if (FoundValue().IsMatch(lastCall))
                return new Documented("Enum.find_value gives back nil when its function gives back nil or false for every item, unless it is given a default.", "Decide what the program should do when nothing is found, and {check}.");
            if (Got().Match(lastCall) is { Success: true } got)
                return new Documented($"{got.Groups["module"].Value}.get gives back nil for a key that is not there, unless it is given a default.", "Give it a default as its third argument, or {check}.");
            if (ListEnd().Match(lastCall) is { Success: true } end)
                return new Documented($"List.{end.Groups["end"].Value} gives back nil for an empty list.", "Decide what the program should do when the list is empty, and {check}.");
            if (At().IsMatch(lastCall))
                return new Documented("Enum.at gives back nil for a place past the end, unless it is given a default.", "Decide what the program should do past the end, and {check}.");
            if (RegexRun().IsMatch(lastCall))
                return new Documented("Regex.run gives back nil when nothing matches.", "Decide what the program should do when nothing matches, and {check}.");
            if (Indexed().Match(lastCall) is not { Success: true } indexed) return null;

            var map = Regex.Escape(indexed.Groups["map"].Value);
            if (!code.Masked.Any(line => Regex.IsMatch(line, $@"^\s*{map}\s*=\s*%\{{"))) return null;

            return new Documented($"{BraceMissingValue.Code(indexed.Groups["map"].Value)} is a map, and a map read with [key] gives back nil for a key it does not have.",
                "Use Map.fetch or Map.get with a default, or {check}.");
        }

        /// <summary>Each parameter that is a name alone, or a name with a default - \\ value - and not one whose name starts with _, which Elixir means to go unused.</summary>
        private static List<(string Type, string Name)> Parameters(string parameters) =>
            [.. TopLevelParts(parameters)
                .Select(parameter => Regex.Match(parameter.Trim(), @"^(?<name>[a-z]\w*)\s*(?:\\\\.*)?$"))
                .Where(match => match.Success)
                .Select(match => ("", match.Groups["name"].Value))];

        /// <summary>The parameters split at the commas between them - not those inside a pattern's brackets.</summary>
        private static IEnumerable<string> TopLevelParts(string parameters)
        {
            var depth = 0;
            var start = 0;
            for (var index = 0; index < parameters.Length; index++)
            {
                if (parameters[index] is '(' or '[' or '{') depth++;
                else if (parameters[index] is ')' or ']' or '}') depth--;
                else if (parameters[index] == ',' && depth == 0)
                {
                    yield return parameters[start..index];
                    start = index + 1;
                }
            }

            if (parameters.Length > start) yield return parameters[start..];
        }
    }
}
