using System.Text.RegularExpressions;
using FixFinder.Core.Analysis.Abstract;
using FixFinder.Core.Analysis.Flow;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Checking;

namespace FixFinder.Core.Analysis.Checks;

/// <summary>
/// A value worked out and then lost: a function's own variable is given a value, and on every way on from there it is given
/// another before anything reads it - <c>area = width * height</c>, then <c>area = width * width</c> - so the first is never
/// used. Most often the second line was meant for another variable, or the first was meant to be used before it.
/// </summary>
/// <remarks>
/// <para>
/// Every way through the function's graph is followed from the line, the ways an exception can go among them, so a handler
/// that reads the variable keeps the value in use; a way that raises an error is not counted either way. A way that reaches
/// the function's end without giving the variable another value means it is a value nothing reads, not one overwritten,
/// and that is said as <see cref="NeverReadCheckId"/> instead.
/// </para>
/// <para>
/// Left alone: a starting value - a literal, None or null, an empty list or a new object made with nothing - which code
/// often gives a variable before it gives it the one it means; each item a for loop gives its variable; a name starting
/// with an underscore, which says its value is not wanted; the top level of a file, whose names any function it calls can
/// read; a variable a nested function or a lambda uses, or one whose address is taken, as either can read it at any time;
/// a C++ reference, and a variable one is bound to, as a value given to either is given to both; and Python's global and
/// nonlocal names.
/// </para>
/// </remarks>
internal static partial class OverwrittenBeforeRead
{
    public const string CheckId = "analysis-overwritten-before-read";

    /// <summary>
    /// A parameter given a value before anything reads the one the caller passed - <c>def area(width, height):</c> and then
    /// <c>width = 5</c> - so the caller's value is never used. A C++ reference and a C# ref or out parameter are left alone,
    /// as giving one a value gives it to the caller's variable, and so is a parameter some way through the function never
    /// gives another value, which is unread rather than replaced.
    /// </summary>
    public const string ParameterCheckId = "analysis-parameter-ignored";

    /// <summary>
    /// A value nothing reads: a function's own variable is given a value, and no way on from there reads it before the
    /// function ends - <c>discounted = price * 0.9</c>, then <c>return price</c> - or the only lines that read it are the ones
    /// giving it its next value, as a total added to in a loop and never used. Left alone besides what the check above leaves
    /// alone: a value given inside a try, which may be worked out only to see whether it raises; a variable kept between calls
    /// (static in C and C++); the variable a with or using statement names; in C++, a value made by a call or a
    /// constructor, as an object such as a lock guard does its work by being made and destroyed; a starting value given
    /// along a chain, a = b = None; and any name the function's own lines write again after the line, so a read a reader
    /// does not keep - inside a format, a computed key, a statement kept only as words - is never mistaken for none. A value
    /// a call gives back is said as a suggestion, as the call still runs and only what it gives back is dropped.
    /// </summary>
    public const string NeverReadCheckId = "analysis-value-never-read";

    public static IEnumerable<AnalysisFinding> Find(IrProgram program, IEnumerable<(IrFunction Function, ControlFlowGraph Graph, IReadOnlySet<string> Locals)> functions,
        SourceText source, string foundBy)
    {
        foreach (var (function, graph, locals) in functions)
        {
            if (function.Name == IrFunction.ModuleBody && program.Language != SourceLanguage.Bash || program.Language == SourceLanguage.Python && ReadsEveryNameItHas(function)) continue;

            // What runs in a shell of its own in a Bash script starts with the script's variables and names none of its own.
            if (program.Language == SourceLanguage.Bash && BashForms.IsAnOwnShell(function)) continue;

            var seenElsewhere = SeenByOtherCode(program, function, source);
            var references = References.Of(function, program.Language);
            bool Followed(string name) => OwnName().IsMatch(name) && !name.StartsWith('_') && !(program.Language == SourceLanguage.Bash && IsBashsOwn(name)) && !function.OuterNames.Contains(name) &&
                                          !function.AddressTaken.Contains(name) && !function.ReadUnseen.Contains(name) && !seenElsewhere.Contains(name) && !SharedByAReference(references, name);
            var watched = locals.Where(Followed).ToHashSet(StringComparer.Ordinal);
            var parameters = function.Parameters.Where(parameter => !parameter.ByReference && Followed(parameter.Name)).ToList();
            if (watched.Count == 0 && parameters.Count == 0) continue;

            // var (least, most) = ends(marks) gives both at once: neither was given by itself to be used.
            var madeWithOthers = IrWalk.Statements(function.Body).OfType<Declare>().Where(made => made.IsOneOfSeveral).Select(made => (made.Span, made.Variable)).ToHashSet();

            var liveIn = LiveIn(graph);
            var keptOrNamedByAStatement = IrWalk.Statements(function.Body)
                .SelectMany(statement => statement switch
                {
                    Declare { Lifetime: not Lifetime.Call } kept => [kept.Variable],
                    Using { Variable: { } named } => IrWalk.Names(named),
                    _ => [],
                })
                .ToHashSet(StringComparer.Ordinal);
            var readOutOfSight = ReadOutOfSight(function, source, program.Language);

            // A C# ref or out parameter, or a C++ reference, is another name for the caller's variable, so the caller reads what it is given.
            var readByTheCaller = function.Parameters.Where(parameter => parameter.ByReference).Select(parameter => parameter.Name).ToHashSet(StringComparer.Ordinal);
            // What a PowerShell script block sets, other code may read: a block handed to Pester's BeforeEach or psake's properties runs in
            // the scope of what comes after it.
            // Nor is what a Bash script's own code sets its alone: a script it is read into has the same variables.
            var ownsWhatItSets = program.Language == SourceLanguage.Bash ? function.Name != IrFunction.ModuleBody : program.Language != SourceLanguage.PowerShell || !function.Name.StartsWith(PowerShellForms.BlockName, StringComparison.Ordinal);
            var neverReadWatched = watched.Where(name => ownsWhatItSets && !keptOrNamedByAStatement.Contains(name) && !readOutOfSight.Contains(name) && !readByTheCaller.Contains(name))
                .ToHashSet(StringComparer.Ordinal);
            var readOnlyByItself = new HashSet<string>(StringComparer.Ordinal);

            // A variable whose only readers are the lines giving it its next value: total += price in a loop, and total never
            // read anywhere else - so all the work that goes into it changes nothing the function does.
            foreach (var name in neverReadWatched)
            {
                if (OnlyReadByItself(graph, name, program.Language) is not { } firstWorkedOut) continue;
                if (WrittenOnOtherLines(graph, name, function, source, program.Language)) continue;
                readOnlyByItself.Add(name);
                var lineWritten = source.Of(firstWorkedOut.Span) is { Length: > 0 } written ? $" (`{written}`)" : "";
                yield return new AnalysisFinding(NeverReadCheckId, firstWorkedOut.Span,
                    $"`{IrText.AsWritten(name)}` is worked out on line {firstWorkedOut.Span.Line}{lineWritten}, but the only lines that read it are the ones that give it " +
                    $"its next value, so nothing `{IrText.AsWritten(function.Name)}` gives back or does depends on it",
                    Severity.Warning, Confidence.Likely, FindingKind.Logic, foundBy)
                {
                    Function = function.FullName,
                };
            }

            // A parameter is given its value by the caller; when every way through the function gives it another before
            // anything reads it, whatever the caller passes is never used. Where nothing reads the other value either, that is said
            // instead, with how to give it to the caller. rustc says it of every parameter, on the line that names it, and swiftc
            // lets no parameter but an inout one be given another value.
            var (neverUsed, lost) = (new List<AnalysisFinding>(), new HashSet<SourceSpan>());
            foreach (var parameter in program.Language is SourceLanguage.Rust or SourceLanguage.Swift ? [] : parameters)
            {
                if (liveIn[graph.Entry].Contains(parameter.Name) || FirstGivenOnEveryWay(graph, parameter.Name) is not { } replaced) continue;

                var replacedWith = GivenBy(replaced) is var (_, value) ? $"`{Said(value, source)}`" : "a new value";
                neverUsed.Add(new AnalysisFinding(ParameterCheckId, replaced.Span,
                    $"`{IrText.AsWritten(parameter.Name)}` is given {replacedWith} on line {replaced.Span.Line} before anything reads it, so the value the caller " +
                    $"passes for `{IrText.AsWritten(parameter.Name)}` is never used",
                    Severity.Warning, Confidence.Likely, FindingKind.Logic, foundBy)
                {
                    Function = function.FullName,
                });
            }

            foreach (var block in graph.Blocks)
            {
                for (var index = 0; index < block.Instructions.Count; index++)
                {
                    if (GivenBy(block.Instructions[index]) is not var (name, value) || !watched.Contains(name) || madeWithOthers.Contains((block.Instructions[index].Span, name))) continue;

                    // A starting value is left alone, as code often gives one first - but not one given to a parameter, which
                    // already holds what the caller passed: reset(count) giving count 0 is a change the caller never sees.
                    var copy = function.Parameters.FirstOrDefault(parameter => parameter.Name == name && !parameter.ByReference);
                    if (copy is not null && program.Language == SourceLanguage.Swift) continue;
                    var startingValue = IsAStartingValue(value);
                    if (startingValue && copy is null || program.Language == SourceLanguage.PowerShell && IsKeptFromBeingPrinted(value)) continue;

                    // Giving a parameter null or None lets go of what it refers to - old JavaScript did it so as not to keep
                    // memory - and is no value the caller was meant to see.
                    if (copy is not null && value is Literal { Kind: LiteralKind.Null }) continue;

                    var given = block.Instructions[index];
                    if (ReadAfter(graph, block, index, name, liveIn)) continue;
                    if (GivenAgainOnEveryWay(graph, block, index, name) is not { Count: > 0 } overwrittenOn)
                    {
                        if (neverReadWatched.Contains(name) && !readOnlyByItself.Contains(name) && block.ExceptionTargets.Count == 0 &&
                            !(program.Language == SourceLanguage.Bash && NamesWhatIsGiven(value)) &&
                            !MadeByACallInCpp(value, program.Language) && !ChainedFromAStartingValue(block, index, value) &&
                            !WrittenAgainLater(name, given.Span.Line, function, source, program.Language) && ReachesTheEndWithoutAnother(graph, block, index, name))
                        {
                            var givenBack = value is Call or NewObject;

                            // A parameter is the function's own copy: the caller's variable keeps its value, which is what is said - for
                            // what a call gives back too, as text = text.strip() in a function that never returns text changes nothing.
                            if (copy is not null)
                            {
                                if (ParameterChangeLost.HandsItToACall(value, copy)) continue;

                                lost.Add(given.Span);
                                yield return new AnalysisFinding(ParameterChangeLost.CheckId, given.Span,
                                    ParameterChangeLost.Said(program, function, copy, Said(value, source), given.Span.Line, source),
                                    Severity.Warning, Confidence.Likely, FindingKind.Logic, foundBy)
                                {
                                    Function = function.FullName,
                                };
                                continue;
                            }

                            yield return new AnalysisFinding(NeverReadCheckId, given.Span,
                                $"`{IrText.AsWritten(name)}` is given `{Said(value, source)}` on line {given.Span.Line}, and no line after it reads `{IrText.AsWritten(name)}` " +
                                $"before `{IrText.AsWritten(function.Name)}` ends, so " +
                                (givenBack ? "what that call gives back is never used - the call itself still runs" : $"the value from line {given.Span.Line} is never used"),
                                givenBack ? Severity.Suggestion : Severity.Warning, Confidence.Likely, FindingKind.Logic, foundBy)
                            {
                                Function = function.FullName,
                            };
                        }

                        continue;
                    }

                    if (startingValue) continue;
                    var again = overwrittenOn.Count == 1 ? $" on line {overwrittenOn.Single()}" : "";
                    yield return new AnalysisFinding(CheckId, given.Span,
                        $"`{IrText.AsWritten(name)}` is given `{Said(value, source)}` on line {given.Span.Line}, then given another value{again} before anything reads it, " +
                        $"so the value from line {given.Span.Line} is never used",
                        Severity.Warning, Confidence.Likely, FindingKind.Logic, foundBy)
                    {
                        Function = function.FullName,
                    };
                }
            }

            foreach (var ignored in neverUsed.Where(ignored => !lost.Contains(ignored.Span))) yield return ignored;
        }
    }

    /// <summary>local scope="$2" only gives what a function takes a name, as another language's parameters have one whether or not they are read.</summary>
    private static bool NamesWhatIsGiven(Expr value) => value is Name { Identifier: ['$', >= '1' and <= '9', ..] };

    /// <summary>
    /// Whether a Bash variable is read by Bash itself, or by a program the script runs, where no line reads it: IFS, PATH and LC_ALL are
    /// written in capitals, as is all that is handed to other programs. $1 is what a function was given, and no variable of its own.
    /// </summary>
    private static bool IsBashsOwn(string name) => name.StartsWith('$') || name.All(letter => !char.IsAsciiLetterLower(letter));

    /// <summary>
    /// Whether the name is a C++ or C# reference, or a variable one is bound to: after <c>int&amp; alias = rows</c>, giving alias a
    /// value gives rows it, and reading either reads both, so neither can be followed on its own.
    /// </summary>
    private static bool SharedByAReference(References references, string name) =>
        references.Same(name).Count > 0 || references.Maybe(name).Count > 0 || references.Outside.Contains(name) || references.Places.ContainsKey(name);

    /// <summary>What languages call not a number, infinity, and the largest and smallest number a type holds.</summary>
    private static readonly HashSet<string> NothingYet = new(StringComparer.Ordinal)
    {
        "NAN", "NaN", "nan", "quiet_NaN", "INFINITY", "Infinity", "INF", "Inf", "inf", "infinity", "PositiveInfinity", "NegativeInfinity",
        "POSITIVE_INFINITY", "NEGATIVE_INFINITY", "INT_MAX", "INT_MIN", "LONG_MAX", "LONG_MIN", "DBL_MAX", "FLT_MAX",
        "MAX_VALUE", "MIN_VALUE", "MaxValue", "MinValue", "MAX", "MIN", "MaxInt", "MinInt", "MaxFloat64",
    };

    /// <summary>A value code often gives a variable first, before the one it means: 0, "", None, null, [] or new List().</summary>
    private static bool IsAStartingValue(Expr value) => value switch
    {
        Literal => true,
        Unary { Operand: Literal } => true,
        CollectionLiteral { Items.Count: 0 } => true,
        NewObject made when made.OnlyMakesRoom || made.Arguments.All(argument => argument.Value is Literal) => true,

        // double least = NAN and int smallest = INT_MAX say there is no value yet, as 0 and None do.
        Name { Identifier: var named } => NothingYet.Contains(named),
        Member { MemberName: var named } => NothingYet.Contains(named),
        Call { Callee: Member { MemberName: var named } } => NothingYet.Contains(named),
        Call { Callee: Name { Identifier: "float" }, Arguments: [{ Value: Literal { Kind: LiteralKind.Text } }] } => true,

        // [string]$name = $null and String name = (String) null: the type is only what the nothing is taken to be.
        Cast typed => IsAStartingValue(typed.Value),
        NextItem => true,
        Opaque or AssignValue => true,
        _ => false,
    };

    /// <summary>
    /// Whether a PowerShell variable may be given the value only so that it is not printed: what a statement gives and nothing takes is
    /// part of the output, so a script writes <c>$removed = $list.Remove($name)</c> of a method it calls for what it does. A call that by
    /// its name only finds something out - Get-Item, [regex]::Escape() - has no other use than what it gives.
    /// </summary>
    private static bool IsKeptFromBeingPrinted(Expr value) => value switch
    {
        Cast converted => IsKeptFromBeingPrinted(converted.Value),
        Call { CalleeName: { } called } => !OnlyFindsOut().IsMatch(called),
        Call => true,
        _ => false,
    };

    [GeneratedRegex(@"^(?:(?:Get|Measure|Select|Compare|ConvertTo|ConvertFrom|Join|Split|Resolve|Test|Format)-|(?:Get|To|Parse$|Escape|Combine$|Trim|Split$|Replace$|Substring$|NewGuid$))", RegexOptions.IgnoreCase)]
    private static partial Regex OnlyFindsOut();

    /// <summary>
    /// The names a nested function or a lambda of this function uses, which may be read whenever they are called - a lambda's
    /// taken from its lines as well, as a reader may keep nothing of what is inside one.
    /// </summary>
    private static HashSet<string> SeenByOtherCode(IrProgram program, IrFunction function, SourceText source)
    {
        var seen = new HashSet<string>(NamesOf(program.Language));

        foreach (var nested in FunctionIndex.Within(program, function))
            seen.UnionWith(IrWalk.Statements(nested.Body).SelectMany(IrWalk.Expressions).SelectMany(IrWalk.Names));

        foreach (var lambda in IrWalk.Statements(function.Body).SelectMany(IrWalk.Expressions).SelectMany(IrWalk.Within)
                     .OfType<Opaque>().Where(opaque => opaque.What is "lambda" or "lambda expression" or "function"))
        {
            seen.UnionWith(IrWalk.Names(lambda));
            for (var line = lambda.Span.Line; line <= Math.Max(lambda.Span.Line, lambda.Span.EndLine); line++)
                if (source.Line(lambda.Span.File, line) is { } written) seen.UnionWith(NamesIn(written));
        }

        return seen;
    }

    /// <summary>The names a line may write: each word, and each with the dollar sign that starts it where names have one.</summary>
    private static IEnumerable<string> NamesIn(string written) => Word().Matches(written).SelectMany(word => new[] { word.Value, "$" + word.Value });

    /// <summary>How a program's names are told apart: PowerShell takes no notice of their case.</summary>
    private static StringComparer NamesOf(SourceLanguage language) => language == SourceLanguage.PowerShell ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>Whether the value given at that instruction can be read: by a later instruction of the block before the name is given another, by a block after it, or by a handler an exception can reach.</summary>
    private static bool ReadAfter(ControlFlowGraph graph, BasicBlock block, int index, string name, IReadOnlyList<HashSet<string>> liveIn)
    {
        // An exception raised anywhere after the line may take the value to a handler that reads it.
        if (block.ExceptionTargets.Any(handler => liveIn[handler].Contains(name))) return true;

        for (var later = index + 1; later < block.Instructions.Count; later++)
        {
            var (uses, gives) = Effect(block.Instructions[later], name);
            if (uses) return true;
            if (gives) return false;
        }

        if (block.Terminator is { } end && Reads(end, name)) return true;
        return graph.Successors(block.Id).Any(next => liveIn[next].Contains(name));
    }

    /// <summary>
    /// The lines that give the name another value on each way on from the instruction - or null when a way reaches the
    /// function's end without one, which makes the value one nothing reads rather than one overwritten. Ways that raise are
    /// not followed.
    /// </summary>
    private static List<int>? GivenAgainOnEveryWay(ControlFlowGraph graph, BasicBlock block, int index, string name)
    {
        var lines = new SortedSet<int>();

        for (var later = index + 1; later < block.Instructions.Count; later++)
            if (Effect(block.Instructions[later], name).Gives) return [block.Instructions[later].Span.Line];

        var visited = new HashSet<int>();
        var waiting = new Stack<int>(NormalWaysOn(graph, block));

        while (waiting.Count > 0)
        {
            var next = waiting.Pop();
            if (!visited.Add(next)) continue;
            if (next == graph.NormalExit) return null;
            if (next == graph.ErrorExit) continue;

            var node = graph.Blocks[next];
            if (node.Instructions.FirstOrDefault(instruction => Effect(instruction, name).Gives) is { } given)
            {
                lines.Add(given.Span.Line);
                continue;
            }

            if (node.Terminator is Raise) continue;
            foreach (var after in NormalWaysOn(graph, node)) waiting.Push(after);
        }

        return lines.Count > 0 ? [.. lines] : null;
    }

    /// <summary>
    /// The first instruction giving the name a value, when every way from the function's start gives it one before the
    /// function ends; null when a way reaches the end without one, which leaves the parameter unread rather than replaced.
    /// </summary>
    private static Instruction? FirstGivenOnEveryWay(ControlFlowGraph graph, string name)
    {
        if (GivenAgainOnEveryWay(graph, graph.Blocks[graph.Entry], -1, name) is not { Count: > 0 } lines) return null;

        return graph.Blocks.SelectMany(block => block.Instructions)
            .Where(instruction => lines.Contains(instruction.Span.Line) && Effect(instruction, name).Gives)
            .OrderBy(instruction => instruction.Span.Line).ThenBy(instruction => instruction.Span.Column)
            .FirstOrDefault();
    }

    /// <summary>
    /// Names read where the function's graph does not show them: in a comprehension's element and conditions, which run
    /// apart with names of their own, and in a statement a reader keeps only as words - Python's del items[key] among them.
    /// </summary>
    private static HashSet<string> ReadOutOfSight(IrFunction function, SourceText source, SourceLanguage language)
    {
        var read = new HashSet<string>(NamesOf(language));

        foreach (var statement in IrWalk.Statements(function.Body))
        {
            foreach (var runApart in IrWalk.Expressions(statement).SelectMany(IrWalk.Within).OfType<Opaque>().Where(opaque => opaque.Apart.Count > 0))
            foreach (var (expression, boundAround) in runApart.Apart.SelectMany(IrWalk.WithinAndApart))
                if (expression is Name { Identifier: var name } && !boundAround.Contains(name) && !runApart.BoundApart.Contains(name)) read.Add(name);

            if (statement is not OpaqueStmt { Parts.Count: 0 } keptAsWords) continue;
            for (var line = keptAsWords.Span.Line; line <= Math.Max(keptAsWords.Span.Line, keptAsWords.Span.EndLine); line++)
                if (source.Line(keptAsWords.Span.File, line) is { } written) read.UnionWith(NamesIn(written));
        }

        return read;
    }

    /// <summary>The last line of the function's own code: where its span ends, or its last statement when the reader kept no end.</summary>
    private static int LastLine(IrFunction function) =>
        IrWalk.Statements(function.Body).Select(statement => Math.Max(statement.Span.Line, statement.Span.EndLine)).Append(function.Span.EndLine)
            .DefaultIfEmpty(function.Span.Line).Max();

    /// <summary>Whether the name is written, as a variable, on any line of the function after the given one.</summary>
    private static bool WrittenAgainLater(string name, int afterLine, IrFunction function, SourceText source, SourceLanguage language)
    {
        for (var line = afterLine + 1; line <= LastLine(function); line++)
            if (source.Line(function.Span.File, line) is { } written && VariablesWritten(written, language).Contains(name)) return true;
        return false;
    }

    /// <summary>
    /// The words a line writes as variables: its comment cut off - after # in Python, PowerShell and Bash, after // or /* in the languages
    /// written with braces - and leaving out a word after a dot, which names a member, not the variable. Text in quotes is
    /// kept, as a format or a template string can read a variable inside it.
    /// </summary>
    private static HashSet<string> VariablesWritten(string line, SourceLanguage language)
    {
        var code = WithoutComment(line, language is SourceLanguage.Python or SourceLanguage.PowerShell or SourceLanguage.Bash);
        return Word().Matches(code)
            .Where(word => code[..word.Index].TrimEnd() is not [.., '.'])
            .SelectMany(word => new[] { word.Value, "$" + word.Value })
            .ToHashSet(NamesOf(language));
    }

    /// <summary>The line up to its comment: the first # outside quotes in Python and PowerShell, the first // or /* in the others.</summary>
    private static string WithoutComment(string line, bool hashStartsAComment)
    {
        char? quote = null;

        for (var index = 0; index < line.Length; index++)
        {
            var character = line[index];
            if (quote is { } open)
            {
                if (character == '\\') index++;
                else if (character == open) quote = null;
                continue;
            }

            if (character is '"' or '\'' or '`') quote = character;
            else if (hashStartsAComment ? character == '#' : character == '/' && index + 1 < line.Length && line[index + 1] is '/' or '*') return line[..index];
        }

        return line;
    }

    /// <summary>Whether the name is written, as a whole word, on a line of the function that does not give it a value.</summary>
    private static bool WrittenOnOtherLines(ControlFlowGraph graph, string name, IrFunction function, SourceText source, SourceLanguage language)
    {
        var givingLines = graph.Blocks.SelectMany(block => block.Instructions)
            .Where(instruction => GivenByAny(instruction) is var (given, _) && given == name || instruction is DeclareInstruction { Variable: var declared } && declared == name)
            .Select(instruction => instruction.Span.Line)
            .ToHashSet();

        for (var line = function.Span.Line; line <= LastLine(function); line++)
            if (!givingLines.Contains(line) && source.Line(function.Span.File, line) is { } written && VariablesWritten(written, language).Contains(name))
                return true;
        return false;
    }

    /// <summary>
    /// Whether the value is a name given a starting value earlier on the same line: a = b = None is kept as b = None and
    /// a = b, and a is then given a starting value as much as b is.
    /// </summary>
    private static bool ChainedFromAStartingValue(BasicBlock block, int index, Expr value)
    {
        if (value is not Name { Identifier: var from }) return false;

        for (var earlier = index - 1; earlier >= 0 && block.Instructions[earlier].Span.Line == block.Instructions[index].Span.Line; earlier--)
            if (GivenBy(block.Instructions[earlier]) is var (given, firstValue) && given == from)
                return IsAStartingValue(firstValue) || ChainedFromAStartingValue(block, earlier, firstValue);

        return false;
    }

    /// <summary>Whether some way on from the instruction that does not raise reaches the function's end without giving the name another value.</summary>
    private static bool ReachesTheEndWithoutAnother(ControlFlowGraph graph, BasicBlock block, int index, string name)
    {
        for (var later = index + 1; later < block.Instructions.Count; later++)
            if (Effect(block.Instructions[later], name).Gives) return false;

        var visited = new HashSet<int>();
        var waiting = new Stack<int>(NormalWaysOn(graph, block));

        while (waiting.Count > 0)
        {
            var next = waiting.Pop();
            if (!visited.Add(next)) continue;
            if (next == graph.NormalExit) return true;
            if (next == graph.ErrorExit) continue;

            var node = graph.Blocks[next];
            if (node.Instructions.Any(instruction => Effect(instruction, name).Gives)) continue;
            foreach (var after in NormalWaysOn(graph, node)) waiting.Push(after);
        }

        return false;
    }

    /// <summary>Whether a Python function reads its variables by their names as text: locals(), vars(), eval and exec see every one.</summary>
    private static bool ReadsEveryNameItHas(IrFunction function) =>
        IrWalk.Statements(function.Body).SelectMany(IrWalk.Expressions).SelectMany(IrWalk.WithinAndApart).Any(part =>
            part.Expression is Call { Callee: Name { Identifier: "locals" or "vars" or "eval" or "exec" or "dir" } });

    /// <summary>A value as a message names it: as the program writes it, where its lines hold it; as the IR writes it back otherwise.</summary>
    private static string Said(Expr value, SourceText source) => source.Whole(value.Span) is { Length: > 0 } written ? written : IrText.AsWritten(value);

    /// <summary>
    /// The first line giving the name a value worked out from something - not a starting value such as 0 - when every line
    /// that reads the name is one giving it its next value, total += price or count++, and at least one is; null otherwise,
    /// and whenever a branch, a return or a raise reads it.
    /// </summary>
    private static Instruction? OnlyReadByItself(ControlFlowGraph graph, string name, SourceLanguage language)
    {
        Instruction? firstWorkedOut = null;
        var updatesItself = false;

        foreach (var block in graph.Blocks)
        {
            if (block.Terminator is { } end && Reads(end, name)) return null;

            foreach (var instruction in block.Instructions)
            {
                if (GivenByAny(instruction) is var (given, value) && given == name)
                {
                    if (MadeByACallInCpp(value, language) || HandedToACallThatMayUseIt(value, name)) return null;
                    updatesItself |= IrWalk.Names(value).Contains(name);
                    if (IsAStartingValue(value)) continue;
                    if (firstWorkedOut is null || (instruction.Span.Line, instruction.Span.Column).CompareTo((firstWorkedOut.Span.Line, firstWorkedOut.Span.Column)) < 0)
                        firstWorkedOut = instruction;
                    continue;
                }

                if (Names(instruction).Contains(name) || instruction is AssignInstruction assign && IrWalk.Binds(assign.Target, name)) return null;
            }
        }

        return updatesItself ? firstWorkedOut : null;
    }

    /// <summary>Calls that only work their answer out: giving one the name does nothing with it besides.</summary>
    private static readonly HashSet<string> OnlyWorkAnAnswerOut = new(StringComparer.OrdinalIgnoreCase)
    {
        "min", "max", "abs", "len", "sum", "round", "int", "float", "str", "bool", "pow", "sqrt", "floor", "ceil", "ceiling", "trunc", "truncate", "fmin", "fmax", "fabs",
        "list", "tuple", "set", "sorted", "reversed", "strip", "lstrip", "rstrip", "trim", "lower", "upper", "toLowerCase", "toUpperCase", "replace", "concat", "substring", "substr",
        "slice", "toString", "parseInt", "parseDouble", "parseFloat", "valueOf", "Number", "String", "append", "add", "subtract", "multiply", "divide", "union", "intersection",
    };

    /// <summary>
    /// Whether the name's next value is made by a call that is given the name and may do something with it - paths = install(paths)
    /// - so what the function does depends on it, however little else reads it. Go's copy(b[at:], text) writes where at says.
    /// </summary>
    private static bool HandedToACallThatMayUseIt(Expr value, string name) =>
        IrWalk.Within(value).OfType<Call>().Any(call => IrWalk.Names(call).Contains(name) && !(call.CalleeName is { } called && OnlyWorkAnAnswerOut.Contains(called))) ||
        IrWalk.Within(value).OfType<Opaque>().Any(written => written.What == "copy" && IrWalk.Names(written).Contains(name));

    /// <summary>
    /// The name and value of any assignment to a plain name, count++ among them: unlike <see cref="GivenBy"/>, also an
    /// assignment expression whose value is the one the name had, which a statement standing alone throws away.
    /// </summary>
    private static (string Name, Expr Value)? GivenByAny(Instruction instruction) => instruction switch
    {
        EvaluateInstruction { Value: AssignValue { Target: Name { Identifier: var name }, Value: var value } } => (name, value),
        _ => GivenBy(instruction),
    };

    /// <summary>In C++, a value made by a call or a constructor: an object such as a lock guard does its work by being made, never read.</summary>
    private static bool MadeByACallInCpp(Expr value, SourceLanguage language) =>
        language == SourceLanguage.Cpp && IrWalk.Within(value).Any(part => part is Call or NewObject);

    private static IEnumerable<int> NormalWaysOn(ControlFlowGraph graph, BasicBlock block) => block.Terminator switch
    {
        Leave => [graph.NormalExit],
        Raise => [],
        _ => block.NormalSuccessors,
    };

    /// <summary>The names each block needs on entry, worked backwards until nothing changes.</summary>
    private static List<HashSet<string>> LiveIn(ControlFlowGraph graph)
    {
        var liveIn = graph.Blocks.Select(_ => new HashSet<string>(StringComparer.Ordinal)).ToList();
        bool changed;

        do
        {
            changed = false;
            foreach (var block in graph.Blocks.Reverse())
            {
                var live = graph.Successors(block.Id).SelectMany(next => liveIn[next]).ToHashSet(StringComparer.Ordinal);
                if (block.Terminator is { } end) live.UnionWith(Names(end));

                foreach (var instruction in Enumerable.Reverse(block.Instructions))
                {
                    if (GivenBy(instruction) is var (given, value))
                    {
                        live.Remove(given);
                        live.UnionWith(IrWalk.Names(value));
                    }
                    else live.UnionWith(Names(instruction));
                }

                // A handler an exception from the block can reach needs its names whatever the block gave.
                foreach (var handler in block.ExceptionTargets) live.UnionWith(liveIn[handler]);

                if (live.SetEquals(liveIn[block.Id])) continue;
                liveIn[block.Id] = live;
                changed = true;
            }
        } while (changed);

        return liveIn;
    }

    /// <summary>
    /// The name an instruction gives a value to, and the value: an assignment to a plain name - <c>result = width * width</c>,
    /// whether a reader keeps it as an assignment or as an assignment expression standing on its own, as JavaScript's and C's
    /// do. Null for any other instruction.
    /// </summary>
    private static (string Name, Expr Value)? GivenBy(Instruction instruction) => instruction switch
    {
        AssignInstruction { Target: Name { Identifier: var name }, Value: var value } => (name, value),
        EvaluateInstruction { Value: AssignValue { Target: Name { Identifier: var name }, Value: var value, ValueBeforeAssigning: false } } => (name, value),
        _ => null,
    };

    /// <summary>Whether an instruction reads the name, and whether it gives it a value of its own.</summary>
    private static (bool Uses, bool Gives) Effect(Instruction instruction, string name) => instruction switch
    {
        _ when GivenBy(instruction) is var (given, value) && given == name => (IrWalk.Names(value).Contains(name), true),
        AssignInstruction assign when IrWalk.Binds(assign.Target, name) => (IrWalk.Names(assign.Value).Contains(name), true),
        _ => (Names(instruction).Contains(name), false),
    };

    /// <summary>Every name an instruction mentions - read, changed inside, or given - except a plain name it gives a value to.</summary>
    private static IEnumerable<string> Names(Instruction instruction) => instruction switch
    {
        _ when GivenBy(instruction) is var (_, value) => IrWalk.Names(value),
        AssignInstruction assign => IrWalk.Names(assign.Target).Concat(IrWalk.Names(assign.Value)),
        EvaluateInstruction evaluate => IrWalk.Names(evaluate.Value),
        ForgetInstruction { ChangesNothing: true } => [],
        ForgetInstruction forget => forget.Names.Concat(forget.Parts.SelectMany(IrWalk.Names)),
        ReleaseInstruction release => IrWalk.Names(release.Resource),
        _ => [],
    };

    private static IEnumerable<string> Names(Terminator terminator) => terminator switch
    {
        Branch branch => IrWalk.Names(branch.Condition),
        Leave { Value: { } value } => IrWalk.Names(value),
        Raise { Exception: { } exception } => IrWalk.Names(exception),
        _ => [],
    };

    private static bool Reads(Terminator terminator, string name) => Names(terminator).Contains(name);

    [GeneratedRegex(@"[A-Za-z_][A-Za-z0-9_]*")]
    private static partial Regex Word();

    /// <summary>A name the program wrote, not one a reader made up for itself: a dollar sign may start one, as it does every variable's in PowerShell.</summary>
    [GeneratedRegex(@"^\$?[A-Za-z][A-Za-z0-9_]*$")]
    private static partial Regex OwnName();
}
