using System.Text.RegularExpressions;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.LocalFixes.Rules;
using FixFinder.Core.Parsing;

namespace FixFinder.Core.Analysis.Dynamic;

/// <summary>One function or method of a file: its name, the line its header is on and the line its body ends on, 1-based.</summary>
internal sealed record BraceFunction(string Name, int Header, int End, IReadOnlyList<(string Type, string Name)> Parameters)
{
    /// <summary>
    /// The line a block of parameters that has to come first in the body ends on - PowerShell's param(...), on a line of its
    /// own - where what the copy puts at the body's start goes instead; or null.
    /// </summary>
    public int? ParametersEndOn { get; init; }
}

/// <summary>What a documented call says of the missing value it gave, and what to do about it.</summary>
/// <param name="WhatToDo">With {check} where "check it is there before the line uses it" goes.</param>
internal sealed record Documented(string Said, string WhatToDo);

/// <summary>What one language written in braces writes and says, for following a missing value through a copy of a program in it.</summary>
internal abstract partial class BraceDialect
{
    /// <summary>The error the language stops with: NullPointerException, TypeError.</summary>
    public abstract string ErrorName { get; }

    /// <summary>The language's words for a missing value: null; undefined and null.</summary>
    public abstract IReadOnlyList<string> MissingWords { get; }

    /// <summary>What a variable that is not missing holds, in words: "an object", "a value".</summary>
    public abstract string SomethingThere { get; }

    /// <summary>What a function that reaches its end without a return gives back, or null where that cannot happen.</summary>
    public abstract string? ReachingTheEndGives { get; }

    /// <summary>Whether a statement always ends in a semicolon, so a line without one is not a whole statement.</summary>
    public abstract bool StatementsEndInSemicolons { get; }

    /// <summary>The file's functions and methods, with the lines their bodies run over.</summary>
    public abstract IEnumerable<BraceFunction> Functions(IReadOnlyList<string> masked);

    /// <summary>A line that gives <paramref name="name"/> a value and holds nothing else, with what it gives as the group "right".</summary>
    public abstract Regex Sets(string name);

    /// <summary>What a line gives the name without saying so - <c>let best;</c> gives undefined - or null.</summary>
    public virtual string? SetsWithoutSaying(string masked, string name) => null;

    /// <summary>
    /// The name given to a call to fill in - C#'s <c>out best</c>, Go's <c>&amp;best</c> - which gives it a value no line
    /// of the copy can print after; or null for a language that has none.
    /// </summary>
    public virtual Regex? FilledIn(string name) => null;

    /// <summary>A statement that prints <paramref name="expression"/> where the program's own output will not be mistaken for it.</summary>
    public abstract string Print(string expression);

    /// <summary>An expression giving the missing value's word - null, undefined - or "value", for what the name holds.</summary>
    public abstract string MissingOrValue(string name);

    /// <summary>An expression giving a parameter's value as text.</summary>
    public abstract string Shown(string type, string name);

    /// <summary>Whether the copy can write a value of the type as text - every type, but a C struct, or a type a C file names for itself.</summary>
    public virtual bool Shows(string type) => true;

    /// <summary>
    /// The type a line declares the name with when it gives it no value - C's <c>struct node *found;</c> - or null, for a
    /// line that does not, or a language whose lines that give no value say nothing of the type.
    /// </summary>
    public virtual string? DeclaredType(string masked, string name) => null;

    /// <summary>
    /// Whether the copy is built with Axiom's crash report, which names where a program that stops without a word stopped -
    /// C's, which Windows stops on a NULL pointer without one.
    /// </summary>
    public virtual bool BuildsTheCopyWithACrashReport => false;

    /// <summary>A line no change should make run only sometimes: a return, a declaration, a block's first line.</summary>
    public abstract Regex NotAStatementToSkip { get; }

    /// <summary>What the language's documentation says of the call on the right of the line that gave the missing value, or null.</summary>
    public abstract Documented? Library(string right, BraceCode code);

    /// <summary>
    /// A line that gives a name a value and holds nothing else - x = 1;, total += mark;, i++; - with the name as "name" and, for
    /// a declaration, its type as "type": what the variable timeline prints a value after.
    /// </summary>
    public abstract Regex SetsAnyName { get; }

    /// <summary>A line that starts an if: <c>if (x)</c>, or Go's <c>if x {</c>.</summary>
    public virtual Regex IfLine => IfInBrackets();

    /// <summary>A line that starts an else if: <c>} else if (x)</c>, or Go's <c>} else if x {</c>.</summary>
    public virtual Regex ElseIfLine => ElseIfInBrackets();

    /// <summary>A line that starts a loop that runs while its condition holds: <c>while (x)</c>, or Go's <c>for x {</c>.</summary>
    public virtual Regex WhileLine => WhileInBrackets();

    /// <summary>
    /// Whether the ifs, else ifs, elses and whiles can be read from the code as it is written - not where the language takes
    /// a keyword written in another case, <c>If</c> or <c>ELSE</c>, as the same word, and the code writes one so.
    /// </summary>
    public virtual bool DecisionsReadAsWritten(IReadOnlyList<string> masked) => true;

    /// <summary>
    /// Whether the copy's error is of the kind the program's was: the same type of exception, as most languages name it.
    /// PowerShell's is told by its id, as the trap that stops its copy at its first error changes the type it names.
    /// </summary>
    public virtual bool SameKind(ParsedError copy, ParsedError original) => copy.ShortExceptionType == original.ShortExceptionType;

    /// <summary>Whether a block ends with a word - Ruby's and Lua's end - rather than with a brace.</summary>
    public virtual bool BlocksEndWithAWord => false;

    /// <summary>The line, 0-based, the block opened on line <paramref name="start"/> closes on, counted as the language counts its blocks - or null.</summary>
    public virtual int? BlockEnd(IReadOnlyList<string> masked, int start) => Brackets.BlockEnd(masked, start);

    /// <summary>For a language whose blocks end with a word: how many blocks a line opens, less how many it ends.</summary>
    public virtual int BlocksOpened(string masked) => 0;

    /// <summary>Whether a line of code, trimmed, ends a statement, so a line put after it runs after it.</summary>
    public virtual bool EndsAStatement(string code) => code.EndsWith(';') || code.EndsWith('{') || code.EndsWith('}');

    /// <summary>The first line of the check that runs a line only when the name holds a value.</summary>
    public virtual string GuardOpening(string name) => $"if ({name} != null) {{";

    /// <summary>What the copy needs put at the end of a line before it can print - Go's imports, on its package line - or nothing.</summary>
    public virtual IEnumerable<(int Line, string Added)> Additions(IReadOnlyList<string> masked) => [];

    /// <summary>How the language's comments and text are blanked when its lines are read: C's, or Lua's.</summary>
    public virtual Syntax Syntax => Syntax.CLike;

    /// <summary>The lines with their comments and text blanked, as the language writes them - Rust's lifetimes are no text.</summary>
    public virtual IReadOnlyList<string> Blanked(IReadOnlyList<string> lines) => CodeText.MaskAll(lines, Syntax);

    /// <summary>One line with its comments and text blanked.</summary>
    public virtual string Blanked(string line) => CodeText.Mask(line, Syntax);

    /// <summary>Whether a line of code, trimmed, opens a block: it ends with {, or Lua's then.</summary>
    public virtual bool OpensABlock(string code) => code.EndsWith('{');

    /// <summary>Where a function's body starts on its header line, blanked - after its { - or null when it starts on the next.</summary>
    public virtual int? BodyStartsAfter(string masked) => masked.LastIndexOf('{') is var brace and >= 0 ? brace + 1 : null;

    /// <summary>
    /// Where the copy's first statement in a function goes on a line, blanked: where its body starts - or, in PowerShell, after
    /// the param(...) the body has to begin with - or null when it goes on the next.
    /// </summary>
    public virtual int? FirstStatementGoesAfter(string masked) => BodyStartsAfter(masked);

    /// <summary>
    /// What holds a parameter's value as the function begins: its name, or - in Perl, whose parameters are copied out of @_
    /// by the function's first line - the item of @_ it is copied from.
    /// </summary>
    public virtual string ParameterValue(int index, string name) => name;

    /// <summary>A statement as it is put where a function's body starts: as it is, or after Ruby's ; when the header has no brackets.</summary>
    public virtual string OpeningStatement(string statement) => statement;

    /// <summary>A return with a print before it that is still one statement, where only one may stand: { print return x; }.</summary>
    public virtual string WrappedReturn(string print, string returned) => "{ " + print + " " + returned + " }";

    /// <summary>The line that ends the check that runs a line only when its value is there: }, or Lua's end.</summary>
    public virtual string GuardClosing => "}";

    /// <summary>What the copy puts before the program's first line - Lua's function that writes a value - or null.</summary>
    public virtual string? BeforeTheFirstLine => null;

    /// <summary>Text as the copy's prints write it: "text", or PHP's 'text', in which a $ is only a $.</summary>
    public virtual string Quoted(string text) => "\"" + text + "\"";

    /// <summary>What joins two pieces of text in the copy's prints: +, or PHP's dot.</summary>
    public virtual string Joining => " + ";

    /// <summary>
    /// Whether a line gives a name a function, whose value says nothing - what follows the = starts with function, (x) =&gt;,
    /// x =&gt; or Java's x -&gt; - and not a value a function worked out, as in members.find(member =&gt; member.id === 2).
    /// </summary>
    public virtual bool GivesAFunction(string masked) => FunctionAfterEquals().IsMatch(masked);

    /// <summary>
    /// Whether the code before a block's { makes the block the body of a function written inside another - Java's x -&gt; {,
    /// JavaScript's (x) =&gt; { and function (x) {, Go's func(x int) { - so a return in it gives back from that function, not
    /// from the one it is written in. False where the language has none the dialect can tell: a return in such a block is
    /// then not printed, and what the function gave back is not said to come from it. For a language whose blocks end with a
    /// word, the line that opens the block.
    /// </summary>
    public virtual bool OpensAFunctionBody(string before) => false;

    /// <summary>
    /// Whether a function with this header gives back the value of its body's last line with no return, as Scala's
    /// def find(...): String = { ... found } does - not one whose result is Unit. The copy prints at that line as it does at
    /// a return, so which line a call ended on can be told. False for a language that gives back only what a return gives.
    /// </summary>
    public virtual bool GivesBackItsLastLine(string maskedHeader) => false;

    /// <summary>
    /// Whether a last line written so is what such a function gives back: any value alone, unless the language says less -
    /// PowerShell only a variable alone, as a command on that line may write nothing.
    /// </summary>
    public virtual bool LastLineGivesBack(string maskedLine) => true;

    /// <summary>
    /// Whether a variable set inside a block - an if's, a loop's - is still set after the block ends. Not in Elixir, where
    /// a name bound inside an if or a case is that block's own: a line setting it is read as setting it only for the lines
    /// of its own block, and of the blocks inside that.
    /// </summary>
    public virtual bool SetsLeaveTheirBlock => true;

    /// <summary>Whether the line starts another branch of the block it is in - Elixir's else, or a case's next clause - whose names are its own.</summary>
    public virtual bool StartsAnotherBranch(string masked) => false;

    /// <summary>
    /// Whether what a library call on a last line given back gives is said, as it is for a line setting a variable - the
    /// documentation's account of when Enum.find gives back nil. Elixir's functions give back their last line, and no
    /// return is written, so the call is there.
    /// </summary>
    public virtual bool SaysWhatALastLinesLibraryCallGives => false;

    /// <summary>The words the first step begins with: "The program stopped on line 10" - or PowerShell's, which printed the error and carried on.</summary>
    public virtual string StoppedOnLine(int line) => $"The program stopped on line {line}";

    /// <summary>What the line did, in a step of the way the value went: "stops", or PowerShell's "prints an error".</summary>
    public virtual string Stops => "stops";

    /// <summary>How the copy was made to stop where the program did, said after what it prints: nothing - or PowerShell's trap.</summary>
    public virtual string HowTheCopyStops => "";

    /// <summary>A line the copy puts after the program's last, where it moves no line - PowerShell's trap - or null.</summary>
    public virtual string? AfterTheLastLine => null;

    /// <summary>
    /// A call to the program's function <paramref name="name"/>: name( - and object.name( too, when <paramref name="onAnObject"/>
    /// - or, for a language whose commands are written without brackets, the name as a command.
    /// </summary>
    public virtual Regex CallTo(string name, bool onAnObject) => new((onAnObject ? @"(?<![\w$])" : @"(?<![\w.$])") + Regex.Escape(name) + @"\s*\(");

    /// <summary>The command a line's right side runs, written without brackets - PowerShell's Find-Member $team "Grace" - or null.</summary>
    public virtual string? CommandRun(string right) => null;

    [GeneratedRegex(@"(?<![=!<>])=(?![=>])\s*(?:async\s+)?(?:function\b|\([^()]*\)\s*(?::[^=]*)?(?:=>|->)|[A-Za-z_$][\w$]*\s*(?:=>|->))")]
    private static partial Regex FunctionAfterEquals();

    [GeneratedRegex(@"^\s*if\s*\(")]
    private static partial Regex IfInBrackets();

    [GeneratedRegex(@"^\s*\}?\s*else\s+if\s*\(")]
    private static partial Regex ElseIfInBrackets();

    [GeneratedRegex(@"^\s*while\s*\(")]
    private static partial Regex WhileInBrackets();
}

/// <summary>
/// Follows a missing value back through a copy of a program written in braces - Java, JavaScript - with a line printed
/// wherever the value could have come from: after each line that sets the variable, as each of the program's functions
/// begins, and at each of their returns and ifs, every one put on the line it is about, so no line moves. Only a copy that
/// stops the way the program did, on the same line, is read; nothing is said of one that did not.
/// </summary>
/// <summary>What a copy of a program that stopped on a missing value showed: where the value came from, and what each variable held.</summary>
public sealed record BraceTraced(RootCause? Cause, IReadOnlyList<VariableHistory> Timeline);

internal static class BraceMissingValue
{
    /// <summary>What every line the copy prints for FixFinder starts with, so the program's own output is never read as one.</summary>
    internal const string Marker = "@@FixFinder@@";

    /// <summary>Between one parameter's value and the next on a line the copy prints.</summary>
    public const string Between = " @@ ";

    /// <param name="value">The missing value's word, as the error said it: null, undefined - or null when it did not say, and what the copy printed says.</param>
    /// <param name="name">The variable the error says was missing, or null when it was what a call gave back.</param>
    /// <param name="calledFunction">The function whose result was used straight away, when <paramref name="name"/> is null.</param>
    /// <param name="calledFrom">The line of the same file the function it stopped in was called from, when the trace says so.</param>
    /// <param name="stoppedTheSameWay">Whether the copy's error is the program's: same kind, same message.</param>
    public static async Task<BraceTraced?> TraceAsync(BraceDialect dialect, string program, SourceFile source, string? typed, int crashLine, int? calledFrom,
        string doing, string? value, string? name, string? calledFunction, Func<ParsedError, bool> stoppedTheSameWay, CancellationToken cancellationToken)
    {
        if (source.Line(crashLine) is null || name is null && (calledFunction is null || value is null)) return null;

        var code = new BraceCode(dialect, source.Lines, dialect.Blanked(source.Lines));
        var stoppedIn = code.FunctionAround(crashLine);

        // A line inside the function it stopped in is not the call that began it - only a function that calls itself has one
        // there, and then which call gave the value cannot be told - so nothing is said of that call.
        if (calledFrom is { } from && stoppedIn is { } inside && inside.Header <= from && from <= inside.End) calledFrom = null;
        var marks = new Marks(dialect, source.Lines, code.Masked);
        foreach (var (line, added) in dialect.Additions(code.Masked)) marks.AtTheEnd(line, added);

        // The lines that set the variable where it stopped, and each of the program's functions: any of them may be the one
        // the missing value came from.
        foreach (var line in name is null ? [] : code.LinesSetting(name, stoppedIn, readOn: crashLine))
            marks.After(line, dialect.Print(dialect.Quoted($"{Marker} set {line} ") + dialect.Joining + dialect.MissingOrValue(name!)), dialect.StatementsEndInSemicolons);

        // A parameter given the caller's own variable: the lines of the caller setting that variable say what they gave it,
        // so the line it got the missing value on can be told - when every line giving it a value is one the copy prints after.
        var caller = calledFrom is { } callerLine ? code.FunctionAround(callerLine) : null;
        var passed = name is not null && stoppedIn is not null && calledFrom is { } callLine ? code.PassedFor(callLine, stoppedIn, name) : null;
        if (passed is not null && code.SetWhereNothingIsPrinted(passed, caller, readOn: calledFrom)) passed = null;
        foreach (var line in passed is null ? [] : code.LinesSetting(passed, caller, readOn: calledFrom).Where(line => line < calledFrom))
            marks.After(line, dialect.Print(dialect.Quoted($"{Marker} outer {line} ") + dialect.Joining + dialect.MissingOrValue(passed!)), dialect.StatementsEndInSemicolons);

        var followed = code.Unique.Values.Where(each => !code.CallsItself(each)).ToList();
        foreach (var each in followed)
        {
            marks.AfterOpening(each.ParametersEndOn ?? each.Header, dialect.Print(dialect.Quoted($"{Marker} call {each.Name}{Between}") + dialect.Joining + code.ParametersShown(each)));
            foreach (var line in code.Returns(each)) marks.WrapReturn(line, dialect.Print(dialect.Quoted($"{Marker} return {each.Name} {line}")));

            // A function that gives back a variable - return best; - says what each line setting it gave it, so where the
            // missing value it gave back came from can be told. Written as any value is, since its type may hold no null.
            foreach (var (line, variable) in code.LinesSettingWhatItReturns(each))
            {
                if (code.TypeOf(variable, "", each) is var returnedType && !dialect.Shows(returnedType)) continue;
                marks.After(line, dialect.Print(dialect.Quoted($"{Marker} inner {line} ") + dialect.Joining + dialect.Shown(returnedType, variable)), dialect.StatementsEndInSemicolons);
            }
        }

        // Each if once, whichever function it is in, so how many times it was checked is counted once.
        foreach (var line in followed.Select(each => (BraceFunction?)each).Append(stoppedIn).SelectMany(code.Ifs).Distinct())
            marks.Before(line, dialect.Print(dialect.Quoted($"{Marker} if {line}")));

        // The variable timeline: each value a variable is given where it stopped, printed after the line that gives it.
        foreach (var (line, variable, type) in code.LinesSettingAny(stoppedIn).Take(MostLinesFollowed))
        {
            if (code.TypeOf(variable, type, stoppedIn) is var heldType && !dialect.Shows(heldType)) continue;
            marks.After(line, dialect.Print(dialect.Quoted($"{Marker} value {line} {variable}{Between}") + dialect.Joining + dialect.Shown(heldType, variable)),
                dialect.StatementsEndInSemicolons);
        }

        // Before everything else on its line, so it is there before any of the program runs: not on a #! line, which has to stay first.
        if (dialect.BeforeTheFirstLine is { } first && Enumerable.Range(1, source.Lines.Count).FirstOrDefault(line => !source.Lines[line - 1].StartsWith("#!", StringComparison.Ordinal)) is > 0 and var firstLine)
            marks.AtTheStart(firstLine, first);

        IReadOnlyList<string> copied = dialect.AfterTheLastLine is { } last ? [.. marks.Lines, last] : marks.Lines;
        if (await Checking.FixRun.RunChangedAsync(source, copied, program, typed, cancellationToken, dialect.BuildsTheCopyWithACrashReport) is not { } run) return null;
        if (run.Error is not { } error || !stoppedTheSameWay(error) || LocalFixContext.OwnFrame(error)?.Line != crashLine) return null;

        var events = run.Lines.Select(line => line.Text.TrimEnd('\r', '\n'))
            .Where(text => text.StartsWith(Marker + " ", StringComparison.Ordinal))
            .Select(text => text[(Marker.Length + 1)..])
            .ToList();
        var story = new Story(dialect, code, events, crashLine, value);

        // Which line last gave the name its value, or that no line did, is told only from the lines the copy printed after - so
        // nothing is said of it when another line gives it a value too.
        var cause = name is null ? story.FromCall(calledFunction!, doing, value!)
            : code.SetWhereNothingIsPrinted(name, stoppedIn, readOn: crashLine) ? null
            : story.FromName(name, doing, stoppedIn, calledFrom, passed, caller);

        return new BraceTraced(cause, Timeline(events, stoppedIn, calledFrom));
    }

    /// <summary>How many lines of where it stopped have their value printed: enough for a beginner's program, not a long file's.</summary>
    private const int MostLinesFollowed = 60;

    /// <summary>
    /// What each variable held where the program stopped, in the order the copy printed it - from the call that began the
    /// function it stopped in, its parameters first - with the last <see cref="VariableHistory.MostKept"/> values of each.
    /// </summary>
    private static IReadOnlyList<VariableHistory> Timeline(List<string> events, BraceFunction? stoppedIn, int? calledFrom)
    {
        var start = stoppedIn is null ? 0 : events.FindLastIndex(said => said.StartsWith($"call {stoppedIn.Name}{Between}", StringComparison.Ordinal));
        if (start < 0) return [];

        var held = new Dictionary<string, List<VariableChange>>(StringComparer.Ordinal);
        var order = new List<string>();
        void Add(string variable, VariableChange change)
        {
            if (!held.TryGetValue(variable, out var changes))
            {
                held[variable] = changes = [];
                order.Add(variable);
            }

            changes.Add(change);
        }

        if (stoppedIn is not null)
        {
            foreach (var given in events[start][$"call {stoppedIn.Name}{Between}".Length..].Split(Between, StringSplitOptions.None))
                if (given.IndexOf(" = ", StringComparison.Ordinal) is > 0 and var equals)
                    Add(given[..equals], new VariableChange(null, Cut(given[(equals + 3)..]), calledFrom));
        }

        for (var index = stoppedIn is null ? 0 : start + 1; index < events.Count; index++)
        {
            if (stoppedIn is not null && events[index].StartsWith($"call {stoppedIn.Name}{Between}", StringComparison.Ordinal)) break;

            var said = events[index];
            if (!said.StartsWith("value ", StringComparison.Ordinal) || said.IndexOf(Between, StringComparison.Ordinal) is not (> 0 and var between)) continue;

            var parts = said[..between].Split(' ');
            if (parts.Length != 3 || !int.TryParse(parts[1], out var line)) continue;
            Add(parts[2], new VariableChange(line, Cut(said[(between + Between.Length)..]), null));
        }

        return [.. order.Select(variable => held[variable] is var changes && changes.Count > VariableHistory.MostKept
            ? new VariableHistory(variable, changes[^VariableHistory.MostKept..], Cut: true)
            : new VariableHistory(variable, held[variable], Cut: false))];
    }

    private static string Cut(string value) => value.Length > 60 ? value[..60] : value;

    /// <summary>
    /// The change that stops the program stopping: line <paramref name="cause"/>.CrashLine runs only when the variable holds
    /// something. Null for a line that is not a statement of its own - a declaration, whose name the lines after it use, a
    /// return, a block's first line, a last line whose value its function gives back - since skipping one of those changes
    /// more than the line.
    /// </summary>
    public static LocalFix? GuardFor(BraceDialect dialect, string ruleId, RootCause cause, SourceFile source, string doing)
    {
        if (cause.ChangeTheCause || !Regex.IsMatch(cause.Name, @"^[A-Za-z_$][\w$]*$") || source.Line(cause.CrashLine) is not { } line) return null;

        var masked = dialect.Blanked(source.Lines);
        var stopped = masked[cause.CrashLine - 1].TrimEnd();
        if (dialect.NotAStatementToSkip.IsMatch(stopped) || dialect.StatementsEndInSemicolons && !stopped.EndsWith(';')) return null;
        if (new BraceCode(dialect, source.Lines, masked) is var code && code.FunctionAround(cause.CrashLine) is { } around && code.LastLineGivenBack(around) == cause.CrashLine) return null;
        if (stopped.Count(c => c is '(') != stopped.Count(c => c is ')') || stopped.Count(c => c is '[') != stopped.Count(c => c is ']') ||
            stopped.Contains('{') || stopped.Contains('}') || stopped.EndsWith(',') || stopped.EndsWith('+')) return null;

        // Nothing before it left open: the line is the whole statement.
        var before = Enumerable.Range(0, cause.CrashLine - 1).Reverse().Select(index => masked[index].TrimEnd()).FirstOrDefault(text => text.Trim().Length > 0) ?? "{";
        if (!before.EndsWith(';') && !before.EndsWith('{') && !before.EndsWith('}') && (dialect.StatementsEndInSemicolons || Regex.IsMatch(before, @"[-+*/%=&|<>?:,(\[.]$"))) return null;

        var indent = CodeText.Indentation(line);
        var step = indent.Contains('\t') ? "\t" : new string(' ', IndentStep(source.Lines));

        return new LocalFix
        {
            RuleId = ruleId,
            Title = $"Run line {cause.CrashLine} only when {cause.Name} is not {cause.Value}",
            Explanation = $"Line {cause.CrashLine} {doing}, and that cannot be done to {cause.Value}. With the check, it runs only when {cause.Name} holds " +
                          $"{dialect.SomethingThere}. What the program should do instead when {cause.Name} is {cause.Value} - say so, or use a value of its own - is yours to decide.",
            File = source.Path,
            StartLine = cause.CrashLine,
            RemoveCount = 1,
            NewLines = [$"{indent}{dialect.GuardOpening(cause.Name)}", $"{indent}{step}{line.TrimStart()}", $"{indent}{dialect.GuardClosing}"],
            OnlyStopsTheFailure = true,
        };
    }

    /// <summary>
    /// How many spaces the file indents a block by: the least any of its lines is indented with spaces - two in a file written
    /// as Dart's guide writes it, four in most - or four for a file with none.
    /// </summary>
    private static int IndentStep(IReadOnlyList<string> lines) =>
        lines.Where(line => line.Trim().Length > 0 && line.StartsWith(' '))
            .Select(line => line.Length - line.TrimStart(' ').Length)
            .DefaultIfEmpty(4)
            .Min() is var least && least is >= 2 and <= 8 ? least : 4;

    public static string Code(string text) => $"`{text}`";

    private static string Times(int times) => times switch
    {
        1 => "once",
        2 => "twice",
        _ => $"{times} times",
    };

    /// <summary>"a", "a and b", "a, b and c".</summary>
    private static string AndJoined(IEnumerable<string> items)
    {
        var all = items.ToList();
        return all.Count <= 1 ? string.Concat(all) : $"{string.Join(", ", all.Take(all.Count - 1))} and {all[^1]}";
    }

    /// <summary>
    /// The copy's lines, with what it prints put on the lines it is about, so no line changes its number - and before a comment
    /// at the end of a line, where it would not run.
    /// </summary>
    /// <param name="masked">The lines with their text and comments blanked, which say where each line's code ends.</param>
    internal sealed class Marks(BraceDialect dialect, IReadOnlyList<string> original, IReadOnlyList<string> masked)
    {
        private readonly string[] _lines = [.. original];

        public IReadOnlyList<string> Lines => _lines;

        /// <summary>
        /// After the line's own statement; a semicolon first where the language lets a line end without one. A line that is the
        /// one statement of an if, else, for or while written without braces gets braces around it and what is put after it,
        /// which would otherwise run whether the line did or not.
        /// </summary>
        public void After(int line, string statement, bool endsInSemicolon)
        {
            var (code, comment) = Split(line);
            var withStatement = code + (endsInSemicolon || code.EndsWith(';') ? " " : "; ") + statement;

            if (BraceCode.LoneStatementStart(dialect, masked, line) is { } start && start <= code.Length &&
                code.StartsWith(original[line - 1][..start], StringComparison.Ordinal))
                withStatement = code[..start] + "{ " + withStatement[start..] + " }";

            _lines[line - 1] = withStatement + comment;
        }

        /// <summary>Puts the text before everything on the line, as it is.</summary>
        public void AtTheStart(int line, string added) => _lines[line - 1] = added + " " + _lines[line - 1];

        /// <summary>Puts the text straight after the line's code, as it is.</summary>
        public void AtTheEnd(int line, string added)
        {
            var (code, comment) = Split(line);
            _lines[line - 1] = code + added + comment;
        }

        /// <summary>
        /// The line as the copy has it so far, cut where its code ends: what is put after its statement goes before the comment
        /// the line ends with, which is as long as the original line is longer than its code.
        /// </summary>
        private (string Code, string Comment) Split(int line)
        {
            var text = _lines[line - 1].TrimEnd();
            var commentLength = original[line - 1].TrimEnd().Length - masked[line - 1].TrimEnd().Length;
            if (commentLength <= 0 || commentLength > text.Length) return (text, "");
            return (text[..^commentLength].TrimEnd(), " " + text[^commentLength..].TrimStart());
        }

        public void Before(int line, string statement)
        {
            var text = _lines[line - 1];
            _lines[line - 1] = CodeText.Indentation(text) + statement + " " + text.TrimStart();
        }

        /// <summary>
        /// Puts the statement where the function's body starts - just inside its opening brace, on the header's line or the
        /// next, or after Lua's header - found in the blanked line, so a brace in a comment or in text is passed over.
        /// </summary>
        public void AfterOpening(int header, string statement)
        {
            for (var line = header; line <= Math.Min(header + 1, _lines.Length); line++)
            {
                var text = _lines[line - 1];
                if ((text == original[line - 1] ? dialect.FirstStatementGoesAfter(masked[line - 1]) : dialect.FirstStatementGoesAfter(text)) is not { } at) continue;
                _lines[line - 1] = text[..at] + " " + dialect.OpeningStatement(statement) + text[at..];
                return;
            }
        }

        /// <summary><c>return x;</c> becomes <c>{ print; return x; }</c>, which still works where a lone statement has to be one.</summary>
        public void WrapReturn(int line, string statement)
        {
            var text = _lines[line - 1];
            if (text != original[line - 1]) return;

            // Found in the masked line, so a ; or a return in a comment or in text is passed over. A last line whose value a
            // function gives back has no return: all of it is what is given back.
            var code = masked[line - 1];
            var (at, end) = BraceCode.ReturnOn(code) ?? (code.Length - code.TrimStart().Length, code.TrimEnd().Length - 1);
            _lines[line - 1] = text[..at] + dialect.WrappedReturn(statement, text[at..(end + 1)]) + text[(end + 1)..];
        }
    }

    /// <summary>What the copy printed, read into what happened, in the program's own terms.</summary>
    private sealed class Story(BraceDialect dialect, BraceCode code, List<string> events, int crashLine, string? wordTheErrorSaid)
    {
        /// <summary>The missing value's word: what the error said, or what the copy printed when it did not say.</summary>
        private string value = wordTheErrorSaid ?? "";

        private string CopyStopped =>
            $"A copy of the program, printing a line wherever the {value} could come from{dialect.HowTheCopyStops}, stopped on line {crashLine} with the same {dialect.ErrorName}.";

        public RootCause? FromName(string name, string doing, BraceFunction? stoppedIn, int? calledFrom, string? passed, BraceFunction? caller)
        {
            var lastSet = events.Select((said, index) => (Said: said.Split(' '), Index: index)).LastOrDefault(each => each.Said is ["set", _, _]);

            // An error that does not say which missing value it was is answered by what the line that last set the name printed.
            if (wordTheErrorSaid is null)
            {
                if (lastSet.Said is not ["set", _, var printed] || !dialect.MissingWords.Contains(printed)) return null;
                value = printed;
            }

            var steps = new List<string> { $"{dialect.StoppedOnLine(crashLine)}: it {string.Format(doing, Code(name))}, but {Code(name)} is {value} there." };
            var evidence = new List<string> { CopyStopped, $"{Code(name)} was {value} when line {crashLine} ran." };
            var involved = new List<int>();
            var path = new List<PathStep>();
            var checkFirst = $"check {Code(name)} is not {value} before line {crashLine} uses it";
            var stopped = $"{dialect.Stops}: it {string.Format(doing, Code(name))}";

            int introduced;
            string whatToDo;

            if (lastSet.Said is null)
            {
                // Nothing in the function set it: a parameter, given the value by the call.
                if (stoppedIn is null || !stoppedIn.Parameters.Any(parameter => parameter.Name == name) || calledFrom is not { } from) return null;

                introduced = from;
                involved.Add(from);
                steps.Add($"{Code(name)} is a parameter of {Code(stoppedIn.Name)}, and the call on line {from}, {Code(code.Text(from))}, gave it {value}.");
                evidence.Add($"No line of {Code(stoppedIn.Name)} set {Code(name)} before line {crashLine}: it held what the call on line {from} gave it.");
                whatToDo = $"Make the call on line {from} give {Code(stoppedIn.Name)} {dialect.SomethingThere} for {Code(name)}, or {checkFirst}.";

                // What gave the call its value, when one of the program's functions on that line did, just before this one began.
                var began = events.FindLastIndex(said => said.StartsWith($"call {stoppedIn.Name}{Between}", StringComparison.Ordinal));
                var giver = code.Unique.Values.FirstOrDefault(other => other.Name != stoppedIn.Name && began > 0 &&
                                                                        dialect.CallTo(other.Name, onAnObject: false).IsMatch(code.Text(from)) &&
                                                                        CallBefore(began, other.Name) is not null);
                var callerName = Named(caller);
                if (giver is not null && CallBefore(began, giver.Name) is { } given)
                {
                    path.Add(new PathStep(0, callerName, from, $"calls {Code(code.CallText(from, giver.Name))}"));
                    whatToDo = $"{SayWhyItGaveIt(giver, given, steps, evidence, involved, from, path, depth: 1)} Or {checkFirst}.";
                }
                else if (passed is not null && began > 0 && OuterSetBefore(began) is var (set, setAt) )
                {
                    // The caller's own variable was given: the line that gave it the missing value in the caller is where it went wrong.
                    introduced = set;
                    involved.Insert(0, set);
                    var (inCaller, ofCaller) = caller is null ? ("At the file's top level", "the file's top level") : ($"In {Code(caller.Name)}", Code(caller.Name));
                    evidence.Add($"Line {set} was the last line of {ofCaller} to set {Code(passed)} before the call on line {from}, and it set it to {value}.");
                    var right = code.AssignedFrom(set, passed);

                    if (right is not null && CalledFunction(right) is { } setBy && code.Unique.TryGetValue(setBy, out var setFunction) &&
                        CallBefore(setAt, setFunction.Name) is { } setCall)
                    {
                        steps.Add($"{inCaller}, {Code(passed)} was set on line {set}, {Code(code.Text(set))}, and {Code(setFunction.Name)} gave back {value}.");
                        path.Add(new PathStep(0, callerName, set, $"calls {Code(code.CallText(set, setFunction.Name))}"));
                        whatToDo = $"{SayWhyItGaveIt(setFunction, setCall, steps, evidence, involved, set, path, depth: 1)} Or {checkFirst}.";
                    }
                    else
                    {
                        steps.Add($"{inCaller}, {Code(passed)} was set to {value} on line {set}: {Code(code.Text(set))}.");
                        whatToDo = $"Give {Code(passed)} {dialect.SomethingThere} on line {set}, or {checkFirst}.";
                    }

                    path.Add(new PathStep(0, callerName, set, $"sets {Code(passed)} to {value}"));
                }

                path.Add(new PathStep(0, callerName, from, $"calls {Code(code.CallText(from, stoppedIn.Name).TrimEnd(';'))}, giving {Code(name)} {value}"));
                path.Add(new PathStep(1, stoppedIn.Name, crashLine, stopped));
            }
            else
            {
                if (lastSet.Said[2] != value || !int.TryParse(lastSet.Said[1], out var made)) return null;

                introduced = made;
                involved.Add(made);
                var right = code.AssignedFrom(made, name);
                evidence.Add($"Line {made} was the last line to set {Code(name)} before line {crashLine}, and it set it to {value}.");
                whatToDo = $"Decide what the program should do when {Code(name)} is {value}: {checkFirst}.";

                if (right == value)
                {
                    steps.Add($"{Code(name)} was set to {value} on line {made}, {Code(code.Text(made))}, and nothing changed it after that.");
                    path.Add(new PathStep(0, Named(stoppedIn), made, $"sets {Code(name)} to {value}"));

                    var neverRan = code.LinesSetting(name, stoppedIn, readOn: crashLine).Where(line => line != made && !events.Any(said => said.StartsWith($"set {line} ", StringComparison.Ordinal))).ToList();
                    foreach (var line in neverRan)
                    {
                        steps.Add(NeverRan(line, events, inThatCall: false));
                        evidence.Add($"Line {line} did not run at all.");
                    }

                    if (neverRan.Count > 0)
                    {
                        whatToDo = $"Give {Code(name)} {dialect.SomethingThere} for when {AndJoined(neverRan.Select(line => $"line {line}"))} " +
                                   $"{(neverRan.Count == 1 ? "does" : "do")} not run, or {checkFirst}.";
                    }
                }
                else
                {
                    steps.Add($"{Code(name)} became {value} on line {made}: {Code(code.Text(made))}.");

                    if (right is not null && CalledFunction(right) is { } called && code.Unique.TryGetValue(called, out var function) &&
                        CallBefore(lastSet.Index, function.Name) is { } call)
                    {
                        path.Add(new PathStep(0, Named(stoppedIn), made, $"calls {Code(code.CallText(made, function.Name))}"));
                        whatToDo = $"{SayWhyItGaveIt(function, call, steps, evidence, involved, made, path, depth: 1)} Or {checkFirst}.";
                        path.Add(new PathStep(0, Named(stoppedIn), made, $"sets {Code(name)} to {value}"));
                    }
                    else if (right is not null && dialect.Library(right, code) is { } documented)
                    {
                        steps.Add(documented.Said);
                        whatToDo = documented.WhatToDo.Replace("{check}", checkFirst, StringComparison.Ordinal);
                    }
                }
            }

            // The line that stopped ends the path; in the parameter case it was put there with the call that gave the value.
            if (path.Count > 0 && path[^1].Line != crashLine) path.Add(new PathStep(0, Named(stoppedIn), crashLine, stopped));

            return new RootCause
            {
                Name = name,
                Value = value,
                CrashLine = crashLine,
                IntroducedLine = introduced,
                IntroducedCode = code.Text(introduced),
                Steps = steps,
                Evidence = evidence,
                LinesInvolved = involved,
                WhatToDo = whatToDo,
                Path = path.Count > 1 ? path : [],
            };
        }

        /// <summary>A function's name for the path, or &lt;module&gt; for the file's own top level.</summary>
        private static string Named(BraceFunction? function) => function?.Name ?? "<module>";

        /// <summary>
        /// The last line of the caller to set the variable it gave, before the call at <paramref name="began"/> - and where that
        /// was printed - when it set it to the missing value; null when none did, or the last one gave something else.
        /// </summary>
        private (int Line, int At)? OuterSetBefore(int began)
        {
            for (var index = began - 1; index >= 0; index--)
            {
                if (events[index].Split(' ', 3) is not ["outer", var line, var held] || !int.TryParse(line, out var set)) continue;
                return held == value ? (set, index) : null;
            }

            return null;
        }

        /// <summary>The value was never kept under a name: a function of the program gave it, and the line used it straight away.</summary>
        public RootCause? FromCall(string functionName, string doing, string missing)
        {
            value = missing;
            if (!code.Unique.TryGetValue(functionName, out var function) || CallBefore(events.Count, functionName) is not { } call) return null;

            var steps = new List<string>
            {
                $"{dialect.StoppedOnLine(crashLine)}: it {string.Format(doing, $"what {Code(functionName)} gave back")}, but {Code(functionName)} gave back {value}.",
            };
            var evidence = new List<string> { CopyStopped };
            var involved = new List<int> { crashLine };
            var where = Named(code.FunctionAround(crashLine));
            var path = new List<PathStep> { new(0, where, crashLine, $"calls {Code(code.CallText(crashLine, functionName))}") };
            var whatToChange = SayWhyItGaveIt(function, call, steps, evidence, involved, crashLine, path, depth: 1);
            path.Add(new PathStep(0, where, crashLine, $"{dialect.Stops}: it {string.Format(doing, $"what {Code(functionName)} gave back")}"));

            return new RootCause
            {
                Name = $"{functionName}(...)",
                Value = value,
                CrashLine = crashLine,
                IntroducedLine = crashLine,
                IntroducedCode = code.Text(crashLine),
                Steps = steps,
                Evidence = evidence,
                LinesInvolved = involved,
                WhatToDo = $"{whatToChange} Or keep what it gives back under a name, and check that is not {value} before line {crashLine} uses it.",
                Path = path,
            };
        }

        /// <summary>
        /// The last call to the function before the event at <paramref name="before"/>, with the events of that call - its own,
        /// not those of the calls made inside it, which are passed over to its return - and where its return was printed.
        /// </summary>
        private (string Given, IReadOnlyList<string> During, int? Returned, int ReturnedAt)? CallBefore(int before, string function)
        {
            var start = -1;
            for (var index = Math.Min(before, events.Count) - 1; index >= 0; index--)
            {
                if (!events[index].StartsWith($"call {function}{Between}", StringComparison.Ordinal)) continue;
                start = index;
                break;
            }

            if (start < 0) return null;

            var during = new List<string>();
            int? returned = null;
            var returnedAt = -1;
            var inside = 0;
            for (var index = start + 1; index < before && index < events.Count; index++)
            {
                // A call made inside this one: its events are its own, up to its return.
                if (events[index].StartsWith("call ", StringComparison.Ordinal))
                {
                    inside++;
                    continue;
                }

                if (inside > 0)
                {
                    if (events[index].StartsWith("return ", StringComparison.Ordinal)) inside--;
                    continue;
                }

                if (events[index].StartsWith("set ", StringComparison.Ordinal) || events[index].StartsWith("outer ", StringComparison.Ordinal)) break;
                if (events[index].StartsWith($"return {function} ", StringComparison.Ordinal) && int.TryParse(events[index].Split(' ')[2], out var line))
                {
                    returned = line;
                    returnedAt = index;
                    break;
                }

                during.Add(events[index]);
            }

            return (events[start][$"call {function}{Between}".Length..], during, returned, returnedAt);
        }

        /// <summary>
        /// Says why the call gave back the missing value, from what that call printed: the return it ended on, or that it reached
        /// its end, and what never ran. Gives back what to change in the function for it to give back something.
        /// </summary>
        private string SayWhyItGaveIt(BraceFunction function, (string Given, IReadOnlyList<string> During, int? Returned, int ReturnedAt) call, List<string> steps,
            List<string> evidence, List<int> involved, int calledFrom, List<PathStep> path, int depth)
        {
            involved.Add(function.Header);
            string whatToChange;

            if (call.Returned is { } returned)
            {
                if (!involved.Contains(returned)) involved.Add(returned);
                steps.Add($"{Code(function.Name)} gave back {value} on line {returned}: {Code(code.Text(returned))}.");
                if (dialect.SaysWhatALastLinesLibraryCallGives && code.LastLineGivenBack(function) == returned && dialect.Library(code.Text(returned).Trim(), code) is { } documented)
                    steps.Add(documented.Said);
                evidence.Add($"{Code(function.Name)}, called from line {calledFrom}, ended on line {returned}, and what it gave back was {value}.");
                whatToChange = $"Decide what {Code(function.Name)} should give back on line {returned}, and whether its callers expect {value}.";
            }
            else if (dialect.ReachingTheEndGives is { } endGives && endGives == value && !code.ReturnsWhereNothingIsPrinted(function))
            {
                steps.Add($"{Code(function.Name)} reached its end without a return, and a function that does gives back {endGives}.");
                whatToChange = $"Give {Code(function.Name)} a return at its end, for when it gets there.";

                // A return in a function written inside it - the function given to forEach - gives back only from that function.
                var within = code.ReturnsOfFunctionsWithin(function).ToList();
                foreach (var (line, openedOn) in within)
                {
                    steps.Add($"Line {line}, {Code(code.Text(line))}, is in a function written inside {Code(function.Name)}, on line {openedOn}, " +
                              $"so it gives back from that function, not from {Code(function.Name)}.");
                }

                evidence.Add($"{Code(function.Name)}, called from line {calledFrom}, reached its end without running a return{(within.Count > 0 ? " of its own" : "")}.");
                if (within.Count > 0)
                {
                    whatToChange = $"Give {Code(function.Name)} a return of its own for what it should give back: the return on line {within[0].Line} " +
                                   $"gives back only from the function on line {within[0].OpenedOn}.";
                }
            }
            else
            {
                steps.Add($"{Code(function.Name)} gave back {value}.");
                path.Add(new PathStep(depth, function.Name, function.Header, $"gives back {value}"));
                return $"Decide what {Code(function.Name)} should give back.";
            }

            var given = call.Given.Split(Between, StringSplitOptions.None).Where(part => part.Length > 0).Select(part => part.Length > 70 ? part[..70] + "..." : part).ToList();
            if (given.Count > 0) steps.Add($"It was called with {AndJoined(given)}.");

            var setFrom = call.Returned is { } gaveBack ? SayWhereTheReturnedVariableGotIt(function, gaveBack, call.During, steps, evidence, involved) : null;

            foreach (var line in code.Returns(function).Where(line => line != call.Returned))
            {
                steps.Add(NeverRan(line, call.During, inThatCall: true));
                evidence.Add($"Line {line} did not {(code.ReturnsAfterItsIf(line) ? "return" : "run")} in that call.");
            }

            // What it gave back was another of the program's calls' value - return found, where found = findMember(id) gave it,
            // or return findMember(id) itself: that call is followed in turn, after this one's own account, and what to change
            // is in it.
            if (call.Returned is { } returnLine && depth <= MostCallsFollowed && GaveAnotherCallsValue(function, returnLine, call, setFrom) is var (inner, innerCall, calledOn, held))
            {
                steps.Add(held is null
                    ? $"Line {returnLine} gives back what {Code(inner.Name)} gave, and it gave back {value}."
                    : $"{Code(inner.Name)}, called on line {calledOn}, gave back {value}.");
                evidence.Add($"{Code(inner.Name)}, called from line {calledOn}, gave back {value} in that call.");
                path.Add(new PathStep(depth, function.Name, calledOn, $"calls {Code(code.CallText(calledOn, inner.Name))}"));
                whatToChange = SayWhyItGaveIt(inner, innerCall, steps, evidence, involved, calledOn, path, depth + 1);
                if (held is not null) path.Add(new PathStep(depth, function.Name, calledOn, $"sets {Code(held)} to {value}"));
            }

            path.Add(call.Returned is { } returnedOn
                ? new PathStep(depth, function.Name, returnedOn, $"gives back {value}: {Code(code.Text(returnedOn))}")
                : new PathStep(depth, function.Name, function.End, $"reaches its end without a return, so gives back {value}"));

            return whatToChange;
        }

        /// <summary>How many calls deep a missing value given back by another call's is followed: more than a program's own chain of helpers.</summary>
        private const int MostCallsFollowed = 8;

        /// <summary>
        /// The other call of the program whose value the call gave back on its return line: return findMember(id), or return
        /// found where the line that last set found in that call - <paramref name="setFrom"/> - was found = findMember(id). The
        /// function, its call, the line it was called from, and the variable that held what it gave.
        /// </summary>
        private (BraceFunction Inner, (string Given, IReadOnlyList<string> During, int? Returned, int ReturnedAt) InnerCall, int Line, string? Held)? GaveAnotherCallsValue(
            BraceFunction function, int returnLine, (string Given, IReadOnlyList<string> During, int? Returned, int ReturnedAt) call, int? setFrom)
        {
            if (call.ReturnedAt < 0) return null;

            var returned = Regex.Match(code.Text(returnLine), @"^\s*return\s+(?<value>.*?)\s*;?\s*$");
            if (returned.Success && CalledFunction(returned.Groups["value"].Value) is { } direct && direct != function.Name &&
                code.Unique.TryGetValue(direct, out var straight) && CallBefore(call.ReturnedAt, straight.Name) is { } straightCall)
                return (straight, straightCall, returnLine, null);

            if (setFrom is not { } set || code.ReturnedName(returnLine) is not { } held || code.AssignedFrom(set, held) is not { } right) return null;
            if (CalledFunction(right) is not { } setBy || setBy == function.Name || !code.Unique.TryGetValue(setBy, out var inner)) return null;

            var printed = events.FindLastIndex(call.ReturnedAt, said => said.StartsWith($"inner {set} ", StringComparison.Ordinal));
            return printed >= 0 && CallBefore(printed, inner.Name) is { } innerCall ? (inner, innerCall, set, held) : null;
        }

        /// <summary>
        /// For a return that gave back a variable of the function - return best; - the line that gave it the missing value in
        /// that call, from what the copy printed after each line setting it, and the lines setting it that never ran. Said only
        /// when the last of those lines to run gave it the missing value, and when no other line of the function gives it a
        /// value; the call's events reach its return, so none are missing.
        /// </summary>
        private int? SayWhereTheReturnedVariableGotIt(BraceFunction function, int gaveBack, IReadOnlyList<string> during, List<string> steps,
            List<string> evidence, List<int> involved)
        {
            if (code.ReturnedName(gaveBack) is not { } returned || code.LinesSetting(returned, function, readOn: gaveBack).ToList() is not { Count: > 0 } setting) return null;
            if (code.SetWhereNothingIsPrinted(returned, function, readOn: gaveBack)) return null;

            var ran = during.Select(said => said.Split(' ', 3))
                .Where(said => said is ["inner", _, _] && int.TryParse(said[1], out var line) && setting.Contains(line))
                .Select(said => (Line: int.Parse(said[1]), Value: said[2]))
                .ToList();
            if (ran.Count == 0 || ran[^1].Value != value) return null;

            var made = ran[^1].Line;
            if (!involved.Contains(made)) involved.Add(made);
            steps.Add($"{Code(returned)} was set to {value} on line {made}, {Code(code.Text(made))}, and nothing changed it after that in that call.");
            evidence.Add($"Line {made} was the last line of {Code(function.Name)} to set {Code(returned)} in that call, and it set it to {value}.");

            foreach (var line in setting.Where(line => ran.All(each => each.Line != line)))
            {
                steps.Add(NeverRan(line, during, inThatCall: true));
                evidence.Add($"Line {line} did not run in that call.");
            }

            return made;
        }

        /// <summary>
        /// That a line never ran - and, when it is the first line under an if that was checked, that the if was never true, which
        /// is the only way past it.
        /// </summary>
        private string NeverRan(int line, IReadOnlyList<string> during, bool inThatCall)
        {
            var isOnTheIfsLine = code.ReturnsAfterItsIf(line);
            var said = $"Line {line}, {Code(code.Text(line))}, {(isOnTheIfsLine ? "gave nothing back" : "never ran")}{(inThatCall ? " in that call" : "")}";

            if (code.IfAbove(line) is { } condition && during.Count(each => each == $"if {condition}") is > 0 and var checks)
                return isOnTheIfsLine ? $"{said}: its test was checked {Times(checks)} and was never true."
                    : $"{said}: the if on line {condition}, {Code(code.Text(condition))}, was checked {Times(checks)} and was never true.";

            return said + ".";
        }

        /// <summary>
        /// The function of the program the right side is a call to - name(...), this.name(...) or Name.name(...), or
        /// object.name(...) where the file declares object as one of its own classes and name is a method of that class - or
        /// null. The call's brackets have to close at the end, so in find(list).get(0) the value is get's, not find's.
        /// </summary>
        private string? CalledFunction(string right)
        {
            if (dialect.CommandRun(right) is { } command) return code.Unique.ContainsKey(command) ? command : null;
            if (Regex.Match(right, @"^(?:await\s+)?(?:(?<receiver>[A-Za-z_$][\w$]*)\.)?(?<function>[A-Za-z_$][\w$]*)\s*\(.*\)$") is not { Success: true } call) return null;

            var masked = dialect.Blanked(right);
            var open = masked.IndexOf('(', call.Groups["function"].Index + call.Groups["function"].Length);
            if (open < 0 || Brackets.ClosingParenthesis(masked, open) != masked.TrimEnd().Length - 1) return null;

            var receiver = call.Groups["receiver"].Value;
            var function = call.Groups["function"].Value;
            if (receiver.Length == 0 || receiver == "this" || receiver[0] is >= 'A' and <= 'Z') return function;

            return code.Unique.TryGetValue(function, out var method) && code.ClassOf(receiver) is { } type && code.InClass(method, type) ? function : null;
        }
    }
}

/// <summary>What a return gives back from: the function it is written in, a function written inside that one, or a block that cannot be told.</summary>
internal enum ReturnFrom
{
    TheFunction,
    AFunctionInside,
    Untold,
}

/// <summary>A file's lines, read once: where its functions are, and what sets, returns and decides in each.</summary>
internal sealed partial class BraceCode(BraceDialect dialect, IReadOnlyList<string> lines, IReadOnlyList<string> masked)
{
    /// <summary>
    /// A line whose one statement is a return with its value: by itself, or straight after an if, an else or both, in braces or not -
    /// <c>if (found == null) return null</c>. Not Kotlin's return@forEach, which leaves only the block it names.
    /// </summary>
    [GeneratedRegex(@"^\s*(?:(?<return>return\b(?!@)[^;{}]*;?)|(?:\}\s*)?(?=else\b|if\b)(?:else\b\s*)?(?:(?<if>if)\b[^{};]*\{\s*(?<return>return\b(?!@)[^;{}]*;?)\s*\}|(?<if>if)\s*\((?:[^()]|\((?:[^()]|\([^()]*\))*\))*\)\s*(?<return>return\b(?!@)[^;{}]*;?)|\{\s*(?<return>return\b(?!@)[^;{}]*;?)\s*\}|(?<return>return\b(?!@)[^;{}]*;?)))\s*$")]
    private static partial Regex ReturnStatement();

    /// <summary>Where the return of a line that holds no other statement starts and ends, 0-based, both of them in it - or null.</summary>
    public static (int At, int End)? ReturnOn(string masked) =>
        ReturnStatement().Match(masked) is { Success: true } line ? (line.Groups["return"].Index, line.Groups["return"].Index + line.Groups["return"].Value.TrimEnd().Length - 1) : null;

    /// <summary>Whether the line's return comes after an if on the line, so that the line can run without returning.</summary>
    public bool ReturnsAfterItsIf(int line) => ReturnStatement().Match(masked[line - 1]) is { Success: true } said && said.Groups["if"].Success;

    [GeneratedRegex(@"^\s*return\s+(?<name>[A-Za-z_$][\w$]*)\s*;?\s*$")]
    private static partial Regex ReturnedVariable();

    /// <summary>The word return, wherever it is on a line - not a variable of that name, $return or Perl's %return.</summary>
    [GeneratedRegex(@"(?<![\w$@%])return\b")]
    private static partial Regex ReturnWord();

    /// <summary>A statement whose block runs as part of the function it is in: an if, else, loop, switch, try, catch, finally and the like.</summary>
    [GeneratedRegex(@"^(?:else|if|elseif|elsif|unless|for|foreach|while|until|do|loop|switch|match|select|try|catch|finally|using|lock|synchronized|fixed|unsafe|checked|unchecked)\b")]
    private static partial Regex ControlWordFirst();

    /// <summary>A case or a default of a switch, whose block follows its colon.</summary>
    [GeneratedRegex(@"^(?:case\b.*|default\s*):$")]
    private static partial Regex CaseLabel();

    /// <summary>An else with its one statement after it on the same line - not an else if, or an else opening a block.</summary>
    [GeneratedRegex(@"^(?<before>\s*(?:\}\s*)?else\s+)(?!if\b|\{)\S")]
    private static partial Regex ElseWithItsStatement();

    /// <summary>An else or a do with nothing after it: the statement on the next line is all it runs.</summary>
    [GeneratedRegex(@"^\s*(?:\}\s*)?(?:else|do)\s*$")]
    private static partial Regex ElseOrDoAlone();

    /// <summary>What comes before the bracket an if, else if, for, foreach or while's condition is written in.</summary>
    [GeneratedRegex(@"^\s*(?:\}\s*)?(?:(?:else\s+)?if|elseif|for|foreach|while)\s*$")]
    private static partial Regex ControlBeforeItsBracket();

    /// <summary>How many lines above a statement the condition of an if, for or while without braces is looked for.</summary>
    private const int MostConditionLines = 20;

    /// <summary>
    /// Where the statement on the line starts when it is the one statement of an if, else, for or while written without
    /// braces - <c>best = member;</c> under <c>if (member.age &gt; 100)</c>, or <c>else best = member;</c> - so a statement put
    /// after it on the line would run whether it did or not; null when it is not one.
    /// </summary>
    public static int? LoneStatementStart(BraceDialect dialect, IReadOnlyList<string> masked, int line)
    {
        if (dialect.BlocksEndWithAWord) return null;

        var text = masked[line - 1];
        if (ElseWithItsStatement().Match(text) is { Success: true } elseLine) return elseLine.Groups["before"].Length;
        if (text.TrimStart().StartsWith('{')) return null;
        var statementStart = text.Length - text.TrimStart().Length;

        var above = line - 2;
        while (above >= 0 && masked[above].Trim().Length == 0) above--;
        if (above < 0) return null;

        var header = masked[above].TrimEnd();
        if (ElseOrDoAlone().IsMatch(header)) return statementStart;
        if (!header.EndsWith(')')) return null;

        // Back from the ) that ends the line above to the ( it closes, over as many lines as the condition takes.
        var depth = 0;
        for (var conditionLine = above; conditionLine >= 0 && conditionLine > above - MostConditionLines; conditionLine--)
        {
            var conditionText = conditionLine == above ? header : masked[conditionLine];
            for (var at = conditionText.Length - 1; at >= 0; at--)
            {
                if (conditionText[at] == ')') depth++;
                else if (conditionText[at] == '(' && --depth == 0)
                    return ControlBeforeItsBracket().IsMatch(conditionText[..at]) ? statementStart : null;
            }
        }

        return null;
    }

    /// <summary>
    /// Whether a line of the function - its header, for a parameter given a default, and any function inside it - or of the
    /// whole file, for its top level, gives the name a value without being one of the lines that set it and hold nothing else,
    /// which the copy prints after: <c>if (found) best = member;</c>, <c>while ((line = reader.readLine()) != null)</c>, Perl's
    /// <c>$best = $m if ...;</c>, or a call given it to fill in. Which line last gave it its value cannot then be told from what
    /// the copy printed. A line writing where the name points - C's and Go's <c>*best = ...</c>, also after an if's condition
    /// or an else - does not give the name itself a value; a declaration's <c>*best = NULL</c>, after a type or a comma, does.
    /// </summary>
    /// <param name="readOn">The line that reads the name, when a set reaches only the lines of its own block: a set in a block that does not reach it is passed over.</param>
    public bool SetWhereNothingIsPrinted(string name, BraceFunction? function, int? readOn = null)
    {
        var printed = LinesSetting(name, function, readOn).ToHashSet();
        var readIn = dialect.SetsLeaveTheirBlock ? null : readOn is { } read ? BlocksAround(read, function) : [];
        var assigned = new Regex($@"(?<![\w.$@%>:])(?<!(?:^|[;{{}}()=!&|?:]|\b(?:else|do))\s*\*+\s*){Regex.Escape(name)}\s*(?:[-+*/%.|&^:]|\|\||&&|\?\?|//|<<|>>|\*\*)?=(?![=>~])");
        var filledIn = dialect.FilledIn(name);
        var (first, last) = function is null ? (1, masked.Count) : (function.Header, function.End);

        for (var line = first; line <= last; line++)
        {
            if (printed.Contains(line)) continue;
            if (readIn is not null && line > (function?.Header ?? 0) && !Reaches(BlocksAround(line, function), readIn)) continue;
            if (assigned.IsMatch(masked[line - 1]) || filledIn?.IsMatch(masked[line - 1]) == true) return true;
        }

        return false;
    }

    public IReadOnlyList<string> Masked => masked;

    /// <summary>The line's code as written, without a comment it ends with - which the masked line, blank there, says.</summary>
    public string Text(int line) => CodeLines.CodeOf(lines[line - 1], masked[line - 1]);

    private readonly List<BraceFunction> _all = [.. dialect.Functions(masked)];

    private Dictionary<string, BraceFunction>? _unique;

    /// <summary>The functions whose name only one function has, so a call by name is a call to it.</summary>
    public IReadOnlyDictionary<string, BraceFunction> Unique => _unique ??= _all
        .GroupBy(function => function.Name, StringComparer.Ordinal)
        .Where(group => group.Count() == 1)
        .ToDictionary(group => group.Key, group => group.Single(), StringComparer.Ordinal);

    /// <summary>The innermost function the line is in, or null for the file's own top level.</summary>
    public BraceFunction? FunctionAround(int line) =>
        _all.Where(function => function.Header <= line && line <= function.End).OrderByDescending(function => function.Header).FirstOrDefault();

    /// <summary>The lines of a function's body - or, for null, of the file's top level - that no function inside it has.</summary>
    private IEnumerable<int> OwnLines(BraceFunction? function)
    {
        var (first, last) = function is null ? (1, masked.Count) : (function.Header + 1, function.End - 1);

        for (var line = first; line <= last; line++)
        {
            var inside = _all.Any(other => other != function && other.Header <= line && line <= other.End &&
                                           (function is null || other.Header > function.Header));
            if (!inside) yield return line;
        }
    }

    /// <summary>
    /// The lines of a function, or the file's top level, that give a name a value and hold nothing else - each with the name
    /// and the type it is declared with there, if it is - leaving out a name given a function, whose value says nothing.
    /// </summary>
    public IEnumerable<(int Line, string Name, string Type)> LinesSettingAny(BraceFunction? function)
    {
        foreach (var line in OwnLines(function))
        {
            var text = masked[line - 1];
            if (dialect.SetsAnyName.Match(text) is not { Success: true } set) continue;
            if (text.Count(c => c == '(') != text.Count(c => c == ')') || text.Count(c => c == '{') != text.Count(c => c == '}')) continue;
            if (dialect.GivesAFunction(text)) continue;
            yield return (line, set.Groups["name"].Value, set.Groups["type"].Value);
        }
    }

    /// <summary>
    /// What a name is declared as - on the line, among the function's parameters, on a line of it that declares it and gives
    /// it a value, or on one that declares it alone - or "".
    /// </summary>
    public string TypeOf(string name, string onTheLine, BraceFunction? function)
    {
        if (onTheLine.Length > 0 && onTheLine is not ("var" or "let" or "const" or "val" or "final")) return onTheLine;
        if (function?.Parameters.FirstOrDefault(parameter => parameter.Name == name) is { Name.Length: > 0 } parameter) return parameter.Type;

        return LinesSettingAny(function).Where(each => each.Name == name).Select(each => each.Type)
                   .FirstOrDefault(type => type.Length > 0 && type is not ("var" or "let" or "const" or "val" or "final"))
               ?? OwnLines(function).Select(line => dialect.DeclaredType(masked[line - 1], name)).FirstOrDefault(type => type is not null)
               ?? "";
    }

    /// <summary>The lines that give the variable a value and hold nothing else: <c>member = findMember(members, 2);</c>.</summary>
    /// <param name="readOn">The line that reads the name, when a set reaches only the lines of its own block: none means the function's own body.</param>
    public IEnumerable<int> LinesSetting(string name, BraceFunction? function, int? readOn = null)
    {
        var sets = dialect.Sets(name);
        var readIn = dialect.SetsLeaveTheirBlock ? null : readOn is { } read ? BlocksAround(read, function) : [];

        foreach (var line in OwnLines(function))
        {
            if (readIn is not null && (dialect.BlocksOpened(masked[line - 1]) != 0 || !Reaches(BlocksAround(line, function), readIn))) continue;
            var text = masked[line - 1];
            if (!sets.IsMatch(text) && dialect.SetsWithoutSaying(text, name) is null) continue;
            if (text.Count(c => c == '(') != text.Count(c => c == ')') || text.Count(c => c == '{') != text.Count(c => c == '}')) continue;
            yield return line;
        }
    }

    /// <summary>
    /// The blocks a line of a function's body, or of the file's top level, is in, outermost first: each the line its block,
    /// or its branch, began on - counted from the blocks each line above opens and ends, as the dialect counts them.
    /// </summary>
    private List<int> BlocksAround(int line, BraceFunction? function)
    {
        var open = new List<int>();

        for (var above = function is null ? 1 : function.Header + 1; above < line; above++)
        {
            var opened = dialect.BlocksOpened(masked[above - 1]);
            for (var closing = opened; closing < 0 && open.Count > 0; closing++) open.RemoveAt(open.Count - 1);
            if (opened == 0 && open.Count > 0 && dialect.StartsAnotherBranch(masked[above - 1])) open[^1] = above;
            for (var opening = 0; opening < opened; opening++) open.Add(above);
        }

        if (open.Count > 0 && dialect.StartsAnotherBranch(masked[line - 1])) open[^1] = line;
        return open;
    }

    /// <summary>Whether a set in the blocks <paramref name="setIn"/> is seen in the blocks <paramref name="readIn"/>: its blocks are the outermost of them.</summary>
    private static bool Reaches(List<int> setIn, List<int> readIn) => setIn.Count <= readIn.Count && setIn.SequenceEqual(readIn.Take(setIn.Count));

    /// <summary>The right side of the line that sets the variable, as written, or what it gives without saying so, or null.</summary>
    public string? AssignedFrom(int line, string name) =>
        dialect.Sets(name).Match(masked[line - 1]) is { Success: true } set
            ? lines[line - 1].Substring(set.Groups["right"].Index, set.Groups["right"].Length)
            : dialect.SetsWithoutSaying(masked[line - 1], name);

    /// <summary>
    /// The caller's own variable given as <paramref name="parameter"/> in the call to <paramref name="function"/> on the line,
    /// by its place among the call's arguments - or null when what was given there is not a plain variable.
    /// </summary>
    public string? PassedFor(int line, BraceFunction function, string parameter)
    {
        var place = function.Parameters.Select(each => each.Name).ToList().IndexOf(parameter);
        var text = masked[line - 1];
        var call = dialect.CallTo(function.Name, onAnObject: true).Match(text);
        if (place < 0 || !call.Success || text[call.Index + call.Length - 1] != '(') return null;

        var open = call.Index + call.Length - 1;
        if (Brackets.ClosingParenthesis(text, open) is not { } close || close < 0) return null;

        var arguments = new List<string>();
        var (depth, start) = (0, open + 1);
        for (var index = open + 1; index <= close; index++)
        {
            if (text[index] is '(' or '[' or '{') depth++;
            else if (text[index] is ')' or ']' or '}' && index < close) depth--;
            if (text[index] == ',' && depth == 0 || index == close)
            {
                arguments.Add(lines[line - 1][start..index].Trim());
                start = index + 1;
            }
        }

        return place < arguments.Count && Regex.IsMatch(arguments[place], @"^[$@%]?[A-Za-z_][\w$]*$") ? arguments[place] : null;
    }

    /// <summary>The call to <paramref name="function"/> on the line, as written - <c>findMember(id)</c> - or the line itself when it is not found.</summary>
    public string CallText(int line, string function)
    {
        var text = masked[line - 1];
        var call = dialect.CallTo(function, onAnObject: true).Match(text);
        if (!call.Success) return Text(line);
        if (text[call.Index + call.Length - 1] != '(') return lines[line - 1][call.Index..CommandEnd(text, call.Index)].TrimEnd();
        if (Brackets.ClosingParenthesis(text, call.Index + call.Length - 1) is not { } close || close < 0) return Text(line);
        return lines[line - 1][call.Index..(close + 1)];
    }

    /// <summary>Whether the function calls itself, which would mix one call's lines up with another's.</summary>
    public bool CallsItself(BraceFunction function) =>
        dialect.CallTo(function.Name, onAnObject: false) is var callToItself && OwnLines(function).Any(line => callToItself.IsMatch(masked[line - 1]));

    /// <summary>Where a command written without brackets ends, from where it starts: at a | or ; - or a ), ] or } it did not open - or the line's end.</summary>
    private static int CommandEnd(string masked, int start)
    {
        var depth = 0;
        for (var index = start; index < masked.Length; index++)
        {
            if (masked[index] is '(' or '[' or '{') depth++;
            else if (masked[index] is ')' or ']' or '}' && depth-- == 0) return index;
            else if (depth == 0 && masked[index] is '|' or ';') return index;
        }

        return masked.Length;
    }

    /// <summary>
    /// The lines of a function with a return the copy prints at: a return that starts its line, in the function's own blocks -
    /// its ifs, elses, loops, switches, trys, catches and finallys - and not in a function written inside it.
    /// </summary>
    public IEnumerable<int> Returns(BraceFunction function) =>
        OwnLines(function).Where(line => ReturnStatement().IsMatch(masked[line - 1]) && ReturnsFrom(function, line, ReturnColumn(line)).From == ReturnFrom.TheFunction)
            .Concat(LastLineGivenBack(function) is { } last ? [last] : []);

    /// <summary>
    /// The last line of a function that gives back its body's last line, when that line is a value alone: the function's
    /// body is in braces closed on a line of their own, and the line is not a declaration, an assignment, a return, a
    /// block's line, nor the end or the start of a statement that runs over more than one line. Null otherwise.
    /// </summary>
    public int? LastLineGivenBack(BraceFunction function)
    {
        // A function whose blocks end with a word closes on that word alone - end - and its body opens on its header's line.
        var closing = dialect.BlocksEndWithAWord ? "end" : "}";
        if (function.End <= function.Header || !dialect.GivesBackItsLastLine(masked[function.Header - 1]) || masked[function.End - 1].Trim() != closing) return null;
        int bodyLine;
        if (dialect.BlocksEndWithAWord) bodyLine = function.Header;
        else if (BodyOpening(function) is var (braceLine, _)) bodyLine = braceLine;
        else return null;

        var last = Enumerable.Range(bodyLine + 1, Math.Max(0, function.End - bodyLine - 1)).LastOrDefault(line => masked[line - 1].Trim().Length > 0);
        if (last == 0) return null;

        var text = masked[last - 1].Trim();
        if (NotAValueAlone().IsMatch(text) || dialect.SetsAnyName.IsMatch(masked[last - 1]) || !dialect.EndsAStatement(text) || !EndsAStatement(last - 1)) return null;
        if (!dialect.LastLineGivesBack(masked[last - 1])) return null;
        return text.Count(c => c == '(') == text.Count(c => c == ')') && text.Count(c => c == '[') == text.Count(c => c == ']') &&
               text.Count(c => c == '{') == text.Count(c => c == '}')
            ? last
            : null;
    }

    /// <summary>
    /// A line that is not a value alone: a block's close, a declaration, a decision, a loop, a return or a throw - or one that
    /// goes on from the line above, starting with a . or an operator that needs something before it.
    /// </summary>
    [GeneratedRegex(@"^(?:[})\]@.]|&&|\|\||==|!=|<=|>=|[*/%^|&<>]|(?:val|var|lazy|def|if|else|for|while|do|match|case|try|catch|finally|return|throw|import|class|object|trait|enum|given|type|private|protected|override|implicit|final|sealed|abstract)\b)")]
    private static partial Regex NotAValueAlone();

    /// <summary>A name alone on a line, all that a last line given back gives.</summary>
    [GeneratedRegex(@"^\s*(?<name>[A-Za-z_$][\w$]*)\s*;?\s*$")]
    private static partial Regex NameAlone();

    /// <summary>
    /// Whether the function has a return the copy does not print at - one after other code on its line, as in
    /// <c>if (x) { return null; }</c>, or one in a block that cannot be told from a function's body - so a call that printed no
    /// return may still have run one, and is not said to have reached the function's end.
    /// </summary>
    public bool ReturnsWhereNothingIsPrinted(BraceFunction function)
    {
        var printed = Returns(function).ToHashSet();

        foreach (var line in OwnLines(function))
        {
            foreach (Match word in ReturnWord().Matches(masked[line - 1]))
            {
                var printedThere = printed.Contains(line) && word.Index == ReturnColumn(line);
                if (!printedThere && ReturnsFrom(function, line, word.Index).From != ReturnFrom.AFunctionInside) return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The returns starting a line inside a function written within this one - the function given to forEach, a lambda - each
    /// with the line that function opens on: they give back from that function, not from this one.
    /// </summary>
    public IEnumerable<(int Line, int OpenedOn)> ReturnsOfFunctionsWithin(BraceFunction function)
    {
        foreach (var line in OwnLines(function))
        {
            if (!ReturnStatement().IsMatch(masked[line - 1])) continue;
            if (ReturnsFrom(function, line, ReturnColumn(line)) is (ReturnFrom.AFunctionInside, var openedOn)) yield return (line, openedOn);
        }
    }

    /// <summary>Where the line's return is - or, for a last line given back without one, its value.</summary>
    private int ReturnColumn(int line) => ReturnOn(masked[line - 1]) is var (at, _) ? at : masked[line - 1].Length - masked[line - 1].TrimStart().Length;

    /// <summary>
    /// What a return at the column of the line gives back from, told from the blocks around it, innermost first, out to the
    /// function's own body: the function, when each is an if, else, loop, switch, try, catch or finally's, a case's, or a block
    /// of its own; a function written inside it, when the first that is not one opens such a function, with the line it opens
    /// on; untold, when it is any other. In a language whose blocks end with a word - Ruby's and Lua's end - the blocks are
    /// counted line by line, and a return is the function's unless one of them opens a function: Lua's function(a, b), Ruby's
    /// lambda; a return in Ruby's do ... end block gives back from the method.
    /// </summary>
    private (ReturnFrom From, int OpenedOn) ReturnsFrom(BraceFunction function, int line, int column)
    {
        if (dialect.BlocksEndWithAWord)
        {
            var opened = 0;
            for (var above = line - 1; above > function.Header; above--)
            {
                opened += dialect.BlocksOpened(masked[above - 1]);
                if (opened <= 0) continue;
                if (dialect.OpensAFunctionBody(masked[above - 1])) return (ReturnFrom.AFunctionInside, above);
                opened = 0;
            }

            return (ReturnFrom.TheFunction, function.Header);
        }
        if (BodyOpening(function) is not var (bodyLine, bodyColumn)) return (ReturnFrom.Untold, function.Header);

        var depth = 0;
        for (var at = line; at >= bodyLine; at--)
        {
            var code = masked[at - 1];
            for (var index = (at == line ? column : code.Length) - 1; index >= 0; index--)
            {
                if (at == bodyLine && index <= bodyColumn) return (ReturnFrom.TheFunction, function.Header);

                if (code[index] == '}') depth++;
                else if (code[index] == '{' && depth > 0) depth--;
                else if (code[index] == '{')
                {
                    var before = StatementBefore(at, index);
                    if (dialect.OpensAFunctionBody(before)) return (ReturnFrom.AFunctionInside, at);
                    if (!RunsAsPartOfTheFunction(before)) return (ReturnFrom.Untold, at);
                }
            }
        }

        return (ReturnFrom.TheFunction, function.Header);
    }

    /// <summary>Where the function's body opens: its {, on its header's line or the next, as the copy finds it - or null.</summary>
    private (int Line, int Column)? BodyOpening(BraceFunction function)
    {
        for (var line = function.Header; line <= Math.Min(function.Header + 1, masked.Count); line++)
        {
            if (dialect.BodyStartsAfter(masked[line - 1]) is { } after && after > 0 && masked[line - 1][after - 1] == '{') return (line, after - 1);
        }

        return null;
    }

    /// <summary>
    /// The code a block's { follows: the line's code before it - or, for a { on a line of its own, the line above - with the
    /// lines above while its brackets are still open, as in an if whose condition runs over two lines.
    /// </summary>
    private string StatementBefore(int line, int column)
    {
        var code = masked[line - 1][..column];
        var above = line - 1;

        if (code.Trim().Length == 0)
        {
            while (above >= 1 && masked[above - 1].Trim().Length == 0) above--;
            if (above < 1) return "";
            code = masked[above - 1];
            above--;
        }

        for (var added = 0; added < MostConditionLines && above >= 1 && code.Count(c => c == ')') > code.Count(c => c == '('); added++, above--)
            code = masked[above - 1] + " " + code;

        return code.Trim();
    }

    /// <summary>
    /// Whether a block after this code runs as part of the function it is in: an if, else, loop, switch, try, catch or finally's,
    /// a case's, or a block of its own - after a ;, a { or a }, or at the start.
    /// </summary>
    private static bool RunsAsPartOfTheFunction(string before)
    {
        var statement = before.TrimStart('}', ' ', '\t');
        if (statement.Length == 0 || statement[^1] is ';' or '{' or '}') return true;
        if (ControlWordFirst().IsMatch(statement) || CaseLabel().IsMatch(statement)) return true;

        // After other code on the line - total = 0; if (x) { - the statement after the last ;, { or } outside brackets.
        var depth = 0;
        for (var index = statement.Length - 1; index >= 0; index--)
        {
            if (statement[index] is ')' or ']') depth++;
            else if (statement[index] is '(' or '[') depth--;
            else if (depth == 0 && statement[index] is ';' or '{' or '}') return RunsAsPartOfTheFunction(statement[(index + 1)..]);
        }

        return false;
    }

    /// <summary>The variable a return gives back, when that is all it gives - return best; or a last line given back, best - or null.</summary>
    public string? ReturnedName(int line)
    {
        var returned = ReturnedVariable().Match(ReturnOn(masked[line - 1]) is var (at, end) ? masked[line - 1][at..(end + 1)] : masked[line - 1]);
        if (!returned.Success && FunctionAround(line) is { } function && LastLineGivenBack(function) == line) returned = NameAlone().Match(masked[line - 1]);

        return returned.Success && returned.Groups["name"].Value is not ("null" or "nil" or "undefined" or "this" or "true" or "false")
            ? returned.Groups["name"].Value
            : null;
    }

    /// <summary>Each line of the function setting a variable one of its returns gives back, with the variable.</summary>
    public IEnumerable<(int Line, string Name)> LinesSettingWhatItReturns(BraceFunction function) =>
        Returns(function).Select(ReturnedName).OfType<string>().Distinct()
            .SelectMany(name => LinesSetting(name, function).Select(line => (line, name)));

    /// <summary>The ifs of a function, or the file's top level, that start a line after a finished statement, so a line put before one runs where it does.</summary>
    public IEnumerable<int> Ifs(BraceFunction? function) =>
        OwnLines(function).Where(line => dialect.IfLine.IsMatch(masked[line - 1]) && EndsAStatement(line - 1));

    private bool EndsAStatement(int line)
    {
        for (var above = line - 1; above >= 0; above--)
        {
            var text = masked[above].TrimEnd();
            if (text.Trim().Length == 0) continue;
            return dialect.EndsAStatement(text);
        }

        return true;
    }

    /// <summary>The if or else if a line is the first statement under, when its block opens on its own line: the line that runs only when it is true.</summary>
    public int? IfAbove(int line)
    {
        if (ReturnsAfterItsIf(line)) return line;
        var braceOnItsOwn = false;

        for (var above = line - 1; above >= 1; above--)
        {
            var text = masked[above - 1].Trim();
            if (text.Length == 0) continue;

            // if (x)  then  {  on the next line: the brace belongs to the if above it.
            if (text == "{" && !braceOnItsOwn)
            {
                braceOnItsOwn = true;
                continue;
            }

            var opens = braceOnItsOwn || dialect.OpensABlock(text);
            return (dialect.IfLine.IsMatch(masked[above - 1]) || dialect.ElseIfLine.IsMatch(masked[above - 1])) && opens ? above : null;
        }

        return null;
    }

    /// <summary>
    /// Each parameter as "name = value", in the program's language, for the copy to print as the function begins - each whose
    /// type the copy can write, in its place among the parameters.
    /// </summary>
    public string ParametersShown(BraceFunction function)
    {
        var shown = function.Parameters
            .Select((parameter, index) => (Parameter: parameter, Index: index))
            .Where(each => dialect.Shows(each.Parameter.Type))
            .Select(each => dialect.Quoted($"{each.Parameter.Name} = ") + dialect.Joining + dialect.Shown(each.Parameter.Type, dialect.ParameterValue(each.Index, each.Parameter.Name)))
            .ToList();

        return shown.Count == 0
            ? dialect.Quoted("")
            : string.Join(dialect.Joining + dialect.Quoted(BraceMissingValue.Between) + dialect.Joining, shown);
    }

    /// <summary>
    /// What a name's declaration in the file says it is: its type, or what it is first given - or null. A TypeScript type
    /// after the name, as in <c>const books: Book[] = [...]</c>, is passed over.
    /// </summary>
    public string? DeclaredAs(string name) =>
        masked.Select(text => Regex.Match(text, $@"(?<type>\b[\w.$]+(?:<[^;=()]*>)?)\s+{Regex.Escape(name)}\s*(?::[^=;()]+)?(?<given>=\s*[^;]*|[;,)])")).FirstOrDefault(match => match.Success) is { } found
            ? found.Groups["type"].Value + (found.Groups["given"].Value.StartsWith('=') ? " " + found.Groups["given"].Value : "")
            : null;

    /// <summary>The file's own class an object is declared as - <c>Library library</c>, or <c>library = new Library()</c> - or null.</summary>
    public string? ClassOf(string name)
    {
        if (DeclaredAs(name) is not { } declared) return null;

        var made = Regex.Match(declared, @"\bnew\s+(?<type>[A-Z][\w$]*)");
        var type = made.Success ? made.Groups["type"].Value : Regex.Match(declared, @"^(?<type>[A-Z][\w$]*)").Groups["type"].Value;
        return type.Length > 0 && ClassLines(type) is not null ? type : null;
    }

    /// <summary>
    /// Whether the function is written inside the file's class of that name - or, as C++ writes a method outside its class,
    /// with the class's name before its own: Member *Team::find(int id) {.
    /// </summary>
    public bool InClass(BraceFunction function, string type) =>
        ClassLines(type) is { } body && (body.First < function.Header && function.End <= body.Last ||
                                         Regex.IsMatch(masked[function.Header - 1], $@"(?<![\w:]){Regex.Escape(type)}\s*::\s*{Regex.Escape(function.Name)}\s*\("));

    /// <summary>The line the file's class of that name begins on and the line its body ends on, 1-based - or null.</summary>
    private (int First, int Last)? ClassLines(string type)
    {
        for (var index = 0; index < masked.Count; index++)
        {
            if (!Regex.IsMatch(masked[index], $@"\bclass\s+{Regex.Escape(type)}\b")) continue;
            return Brackets.BlockEnd(masked, index) is { } end ? (index + 1, end + 1) : null;
        }

        return null;
    }
}
