using System.Text.RegularExpressions;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.LocalFixes.Rules;
using FixFinder.Core.Parsing;

namespace FixFinder.Core.Analysis.Dynamic;

/// <summary>
/// The root cause of a PowerShell script calling a method on $null, or taking an item out of it: the variable that held
/// $null, the line that gave it $null, and - when one of the script's own functions gave it - which return gave back $null
/// and why the others never ran. A function that ends on a variable alone, $found, writes it out as what it gives back, so
/// that line is read as a return of it.
/// </summary>
/// <remarks>
/// PowerShell prints "You cannot call a method on a null-valued expression." and "Cannot index into a null array." and
/// carries on, naming neither the variable nor where on the line. What was $null is read from the line: the one method it
/// calls, or the one item it takes, on a variable - <c>$found.ToUpper()</c> - or on a property of one,
/// <c>$found.Name.ToUpper()</c>, where reading Name from $null gives $null too, so the variable is said to be $null only
/// when the copy printed that it was. <see cref="BraceMissingValue"/> then runs a copy of the script that prints where its
/// $null could have come from, with a trap after its last line that stops it at its first error. PowerShell's error names
/// no call that led to the line, so a parameter the call gave $null is not followed.
/// </remarks>
public static partial class PowerShellNullOrigin
{
    private const string MethodOnNull = "You cannot call a method on a null-valued expression.";

    private const string IndexIntoNull = "Cannot index into a null array.";

    /// <summary>A variable, and one property of it, before the line's .Method( - PowerShell writes no space before the bracket of a method call.</summary>
    [GeneratedRegex(@"(?<![\w$:])(?<name>\$[A-Za-z_]\w*)(?:\.(?<property>[A-Za-z_]\w*))?\.(?<method>[A-Za-z_]\w*)\(")]
    private static partial Regex MethodCalledOnAVariable();

    /// <summary>Any method call on the line - .Name( - but not a static one, [Math]::Round(.</summary>
    [GeneratedRegex(@"\.[A-Za-z_]\w*\(")]
    private static partial Regex AnyMethodCall();

    /// <summary>A variable, and one property of it, before the line's [ that takes an item.</summary>
    [GeneratedRegex(@"(?<![\w$:])(?<name>\$[A-Za-z_]\w*)(?:\.(?<property>[A-Za-z_]\w*))?\[")]
    private static partial Regex ItemTakenFromAVariable();

    /// <summary>A [ that takes an item out of what is just before it - not the [ of a type, [int]$x, which follows a space or a bracket.</summary>
    [GeneratedRegex(@"(?<=[\w)\]])\[")]
    private static partial Regex AnyItemTaken();

    /// <summary>
    /// What gives a variable a value without a line of the copy printing after it, or reads code the copy does not mark: a
    /// scope's name, ${...}, the commands that set a variable by its name, a variable named for a command to fill in, a
    /// [ref], a script dot-sourced or text run as code.
    /// </summary>
    [GeneratedRegex(@"\$(?:script|global|local|private|using):|\$\{|\b(?:Set|New|Remove|Clear)-Variable\b|-(?:OutVariable|ov|PipelineVariable|pv|ErrorVariable|ev|WarningVariable|wv|InformationVariable|iv)\b|\[ref\]|\bInvoke-Expression\b|\biex\b|^[ \t]*\.\s+\S", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex SetOutOfSight();

    /// <summary>PowerShell's own variables, which the script does not set.</summary>
    private static readonly HashSet<string> Automatic = new(StringComparer.OrdinalIgnoreCase)
    {
        "$_", "$PSItem", "$this", "$args", "$input", "$null", "$true", "$false", "$Error", "$Matches", "$PSBoundParameters",
        "$MyInvocation", "$Host", "$PSScriptRoot", "$PSCommandPath", "$LASTEXITCODE", "$ExecutionContext", "$Home", "$PID",
        "$PWD", "$ShellId", "$StackTrace", "$foreach", "$switch", "$sender", "$EventArgs", "$Event", "$PSVersionTable",
    };

    private static readonly PowerShellDialect PowerShell = new();

    /// <summary>How this language is written, for a copy of a script in it that prints what each condition around a line read.</summary>
    internal static BraceDialect Dialect => PowerShell;

    /// <summary>
    /// Runs a copy of the script with the places the $null could have come from marked, and says where it came from - or
    /// null when the line does not show what held it, something gives the variable a value no line of the copy prints after,
    /// or the copy does not stop the same way.
    /// </summary>
    /// <param name="program">The script that is run.</param>
    /// <param name="errorCode">PowerShell's id for the error: InvokeMethodOnNull or NullArray.</param>
    public static Task<BraceTraced?> TraceAsync(string program, string? typed, string? errorCode, string message, int crashLine,
        CancellationToken cancellationToken)
    {
        if (SourceFile.Read(program) is not { } source || source.Line(crashLine) is not { } line) return Task.FromResult<BraceTraced?>(null);

        var masked = PowerShell.Blanked(source.Lines);
        if (Read(errorCode, message, line, masked[crashLine - 1]) is not var (doing, name, value)) return Task.FromResult<BraceTraced?>(null);
        if (!FollowedAsWritten(masked, name)) return Task.FromResult<BraceTraced?>(null);

        return BraceMissingValue.TraceAsync(PowerShell, program, source, typed, crashLine, null, doing, value, name, null,
            error => error.LanguageId == "powershell" && error.ErrorCode == errorCode && error.Message == message, cancellationToken);
    }

    /// <summary>The change that makes the line it printed the error on run only when the variable is not $null - or null for a line no such change suits.</summary>
    public static LocalFix? GuardFor(RootCause cause, SourceFile source, string doing) =>
        BraceMissingValue.GuardFor(PowerShell, "powershell-null-guard", cause, source, doing);

    /// <summary>
    /// What the line did with the $null, the variable that held it, and the word for it when the error itself shows it - read
    /// from PowerShell's id and message and the line, as written and with its text blanked. The variable is the one the line's
    /// only method call, or only item taken, is on - itself, or one property of it, whose $null is told only by the copy.
    /// Null when the error is neither of these, the line has more than one, or $( ) in its text, which could hold another.
    /// </summary>
    public static (string Doing, string Name, string? Value)? Read(string? errorCode, string message, string line, string masked)
    {
        if (line.Contains("$(", StringComparison.Ordinal)) return null;

        Match held;
        string doing;
        if (errorCode == "InvokeMethodOnNull" && message == MethodOnNull)
        {
            if (AnyMethodCall().Matches(masked).Count != 1 || MethodCalledOnAVariable().Match(masked) is not { Success: true } call) return null;
            (held, doing) = (call, $"calls {call.Groups["method"].Value} on ");
        }
        else if (errorCode == "NullArray" && message == IndexIntoNull)
        {
            if (AnyItemTaken().Matches(masked).Count != 1 || ItemTakenFromAVariable().Match(masked) is not { Success: true } taken) return null;
            (held, doing) = (taken, "takes an item out of ");
        }
        else
        {
            return null;
        }

        var name = held.Groups["name"].Value;
        if (Automatic.Contains(name)) return null;

        return held.Groups["property"] is { Success: true } property
            ? (doing + $"the {property.Value} of {{0}}", name, null)
            : (doing + "{0}", name, "$null");
    }

    /// <summary>
    /// Whether the variable can be followed by what the copy prints: every line of the script writes it, and each of its own
    /// functions, the same way - PowerShell would take $Found for $found - nothing gives it a value out of the copy's sight,
    /// and no foreach takes it as its loop's variable.
    /// </summary>
    private static bool FollowedAsWritten(IReadOnlyList<string> masked, string name)
    {
        var whole = string.Join("\n", masked);
        if (SetOutOfSight().IsMatch(whole)) return false;
        if (Regex.IsMatch(whole, $@"\bforeach\s*\(\s*{Regex.Escape(name)}\s+in\b", RegexOptions.IgnoreCase)) return false;

        var named = PowerShell.Functions(masked).Select(function => function.Name).Append(name);
        return named.All(each => Regex.Matches(whole, $@"(?<![\w$-]){Regex.Escape(each)}(?![\w-])", RegexOptions.IgnoreCase)
            .All(written => written.Value == each));
    }

    /// <summary>
    /// How PowerShell writes what following a $null needs: its functions and their parameters, what sets a variable, and a line
    /// printed to standard error - with [Console]::Error, which no pipeline catches, so what a function gives back is unchanged.
    /// </summary>
    private sealed partial class PowerShellDialect : BraceDialect
    {
        /// <summary>function Name, its parameters in brackets or none, then its { - or a { and param(...) on the same line.</summary>
        [GeneratedRegex(@"^\s*function\s+(?<name>[A-Za-z_]\w*(?:-\w+)*)\s*(?:\((?<parameters>[^()]*)\))?\s*(?:(?<brace>\{)\s*(?<rest>.*))?$", RegexOptions.IgnoreCase)]
        private static partial Regex FunctionHeader();

        /// <summary>param( at the start of what is left of a line - the block of parameters a body has to begin with.</summary>
        [GeneratedRegex(@"^\s*param\s*\(", RegexOptions.IgnoreCase)]
        private static partial Regex ParamOpening();

        /// <summary>An attribute alone on its line, [CmdletBinding()] or [OutputType([string])], which may come before a param(...).</summary>
        [GeneratedRegex(@"^\s*\[[A-Za-z_][\w.]*\s*\(.*\)\]\s*$")]
        private static partial Regex AttributeAlone();

        /// <summary>A variable alone on its line, $found, which writes its value out.</summary>
        [GeneratedRegex(@"^\s*\$[A-Za-z_]\w*\s*$")]
        private static partial Regex VariableAlone();

        /// <summary>A return and the like, a block's first line, and a line that sets a variable, which the lines after it use.</summary>
        [GeneratedRegex(@"^\s*(?:return|throw|break|continue|exit|if|else|elseif|for|foreach|while|do|until|switch|try|catch|finally|trap|function|filter|param|begin|process|end|class)\b|^\s*(?:\[[\w.\[\]]+\]\s*)?\$\w+\s*(?:[-+*/%])?=(?!=)", RegexOptions.IgnoreCase)]
        private static partial Regex NotToSkip();

        [GeneratedRegex(@"^\s*(?:\[(?<type>[\w.]+(?:\[\])?)\]\s*)?(?<name>\$[A-Za-z_]\w*)\s*(?:[-+*/%])?=(?!=)\s*\S(?:.*[^\s|,`])?\s*$|^\s*(?<name>\$[A-Za-z_]\w*)(?:\+\+|--)\s*$")]
        private static partial Regex SetsAny();

        [GeneratedRegex(@"^\s*\}?\s*elseif\s*\(", RegexOptions.IgnoreCase)]
        private static partial Regex ElseIfInBrackets();

        /// <summary>
        /// Where a PowerShell line ends its statement: after a name, a number, text, a closing bracket, a block's opening, ++
        /// or --, or a here-string's close - not after a pipe, a comma, a backtick or an operator such as -and, after which the
        /// statement goes on. A command's switch, Get-ChildItem -Recurse, reads as such an operator, so the line after it is
        /// not taken for a statement's start.
        /// </summary>
        [GeneratedRegex(@"^(?!.*\s-[A-Za-z]+$).*(?:[\w)\]}""'{]|[""']@|\+\+|--)$")]
        private static partial Regex StatementEnd();

        /// <summary>if, elseif, else or while as a word of the code, in whatever case it is written.</summary>
        [GeneratedRegex(@"(?<![\w$.-])(?:if|elseif|else|while)(?![\w-])", RegexOptions.IgnoreCase)]
        private static partial Regex DecisionWord();

        /// <summary>= { - a script block given to a variable, whose value says nothing of what it gives back.</summary>
        [GeneratedRegex(@"(?<![=!<>])=(?!=)\s*\{")]
        private static partial Regex ScriptBlockGiven();

        /// <summary>A command written without brackets, with what it is given and no pipeline after it.</summary>
        [GeneratedRegex(@"^(?<command>[A-Za-z_]\w*(?:-\w+)*)(?:\s+[^|;]*)?$")]
        private static partial Regex CommandAlone();

        /// <summary>A hashtable's item, $ages['Bob'] or $ages.Bob, with the hashtable as "table".</summary>
        [GeneratedRegex(@"^\$(?<table>[A-Za-z_]\w*)(?:\[[^\[\]]+\]|\.[A-Za-z_]\w*)$")]
        private static partial Regex HashtableItem();

        /// <summary>A pipeline ending in Where-Object, or in Where-Object and Select-Object -First 1.</summary>
        [GeneratedRegex(@"\|\s*(?:Where-Object|where|\?)\s*\{[^|]*\}\s*(?:\|\s*Select-Object\s+-First\s+1\s*)?$", RegexOptions.IgnoreCase)]
        private static partial Regex WhereObjectLast();

        public override string ErrorName => "error";

        public override Regex SetsAnyName => SetsAny();

        public override IReadOnlyList<string> MissingWords { get; } = ["$null"];

        public override string SomethingThere => "a value";

        /// <summary>
        /// Not said: a PowerShell function gives back everything it writes and does not keep, return or not, so one that reached
        /// its end may have given back something written before it.
        /// </summary>
        public override string? ReachingTheEndGives => null;

        /// <summary>
        /// Every function: it gives back all it writes out and does not keep, so a last line that writes a value is one way it
        /// gives one back. A caller that got $null got nothing else - what was written before would be in what it got.
        /// </summary>
        public override bool GivesBackItsLastLine(string maskedHeader) => true;

        /// <summary>Only a variable alone, $found: a command on the last line may write nothing out - Write-Host writes to the screen.</summary>
        public override bool LastLineGivesBack(string maskedLine) => VariableAlone().IsMatch(maskedLine);

        public override bool StatementsEndInSemicolons => false;

        public override bool EndsAStatement(string code) => StatementEnd().IsMatch(code);

        public override Regex NotAStatementToSkip => NotToSkip();

        public override Regex ElseIfLine => ElseIfInBrackets();

        /// <summary>Only when every if, elseif, else and while is written in small letters, as the lines that read them look for.</summary>
        public override bool DecisionsReadAsWritten(IReadOnlyList<string> masked) =>
            masked.All(line => DecisionWord().Matches(line).All(word => word.Value == word.Value.ToLowerInvariant()));

        public override bool SameKind(ParsedError copy, ParsedError original) => copy.ErrorCode == original.ErrorCode;

        public override Syntax Syntax => Syntax.PowerShell;

        public override string GuardOpening(string name) => $"if ($null -ne {name}) {{";

        /// <summary>In single quotes, where PowerShell reads a $ as a $, and '' is a quote.</summary>
        public override string Quoted(string text) => "'" + text.Replace("'", "''", StringComparison.Ordinal) + "'";

        /// <summary>No braces: { } on its own is a script block, which PowerShell would write out rather than run.</summary>
        public override string WrappedReturn(string print, string returned) => print + " " + returned;

        /// <summary>After a ;, which a param(...) block needs before anything is put on its line.</summary>
        public override string OpeningStatement(string statement) => "; " + statement;

        public override bool GivesAFunction(string masked) => ScriptBlockGiven().IsMatch(masked);

        public override string StoppedOnLine(int line) => $"The program printed an error on line {line} and carried on";

        public override string Stops => "prints an error";

        public override string HowTheCopyStops => " and made to stop at its first error";

        /// <summary>
        /// A trap stops the script at the first error it meets, wherever in its scope the trap is written - so after the last
        /// line, where it moves none - as PowerShell carries on past the error otherwise, and the copy's prints after it would
        /// be mixed with the ones before.
        /// </summary>
        public override string AfterTheLastLine => "trap { break }";

        /// <summary>The function's name as a command: Find-Member $team "Grace", written without brackets.</summary>
        public override Regex CallTo(string name, bool onAnObject) => new($@"(?<![\w$-]){Regex.Escape(name)}(?![\w-])");

        public override string? CommandRun(string right) =>
            CommandAlone().Match(Blanked(right).Trim()) is { Success: true } command ? command.Groups["command"].Value : null;

        /// <summary>
        /// After the param(...) a body begins with, when it is on the line, or after the line's last { - or, on the line a
        /// param(...) written over several lines ends on, after its ).
        /// </summary>
        public override int? FirstStatementGoesAfter(string masked)
        {
            var brace = masked.LastIndexOf('{');
            var parameters = ParamOpening().Match(brace >= 0 ? masked[(brace + 1)..] : masked);
            if (parameters.Success)
            {
                var opening = (brace >= 0 ? brace + 1 : 0) + parameters.Index + parameters.Length - 1;
                return Brackets.ClosingParenthesis(masked, opening) is { } closing and >= 0 ? closing + 1 : null;
            }

            if (brace >= 0) return brace + 1;
            return ClosingOpenedAbove(masked) is { } closingAbove ? closingAbove + 1 : null;
        }

        /// <summary>The last ) on the line whose ( is on a line above it - or null when every ) on it was opened on it.</summary>
        private static int? ClosingOpenedAbove(string masked)
        {
            var (depth, closing) = (0, (int?)null);
            for (var index = 0; index < masked.Length; index++)
            {
                if (masked[index] == '(') depth++;
                else if (masked[index] == ')' && --depth < 0) (closing, depth) = (index, 0);
            }

            return closing;
        }

        public override IEnumerable<BraceFunction> Functions(IReadOnlyList<string> masked)
        {
            for (var index = 0; index < masked.Count; index++)
            {
                if (FunctionHeader().Match(masked[index]) is not { Success: true } header) continue;
                if (Brackets.BlockEnd(masked, index) is not { } end) continue;

                // The parameters: in brackets after the name, or in the param(...) the body begins with - on the line of its {,
                // or on the first line of code after it and after the attributes above it, [CmdletBinding()] and the like -
                // whose ) may be lines further on. Attributes with no param(...) after them are not followed.
                var parameters = header.Groups["parameters"].Value;
                int? parametersEndOn = null;
                var rest = header.Groups["rest"];
                if (rest.Value.Trim().Length > 0)
                {
                    if (ParamOpening().Match(rest.Value) is { Success: true } onTheLine)
                    {
                        if (ParamBlock(masked, index, rest.Index + onTheLine.Index + onTheLine.Length - 1, end) is not { } own) continue;
                        parameters = own.Parameters;
                        if (own.ClosesOn != index) parametersEndOn = own.ClosesOn + 1;
                    }
                }
                else
                {
                    var brace = header.Groups["brace"].Success ? index : NextCode(masked, index + 1, end) is { } next && masked[next].Trim() == "{" ? next : -1;
                    if (brace < 0) continue;

                    var firstCode = NextCode(masked, brace + 1, end);
                    var afterAttributes = firstCode;
                    while (afterAttributes is { } attribute && AttributeAlone().IsMatch(masked[attribute])) afterAttributes = NextCode(masked, attribute + 1, end);

                    if (afterAttributes is { } paramLine && ParamOpening().Match(masked[paramLine]) is { Success: true } opening)
                    {
                        if (ParamBlock(masked, paramLine, opening.Index + opening.Length - 1, end) is not { } own) continue;
                        (parameters, parametersEndOn) = (own.Parameters, own.ClosesOn + 1);
                    }
                    else if (afterAttributes != firstCode)
                    {
                        continue;
                    }
                }

                yield return new BraceFunction(header.Groups["name"].Value, index + 1, end + 1, Parameters(parameters)) { ParametersEndOn = parametersEndOn };
            }
        }

        public override Regex Sets(string name) =>
            new($@"^\s*(?:\[[\w.\[\]]+\]\s*)?{Regex.Escape(name)}\s*=(?!=)\s*(?<right>\S(?:.*[^\s|,`])?)\s*$");

        public override string Print(string expression) => $"[Console]::Error.WriteLine({expression});";

        public override string MissingOrValue(string name) => $"$(if ($null -eq {name}) {{ '$null' }} else {{ 'value' }})";

        /// <summary>The value as JSON on one line - {"Name":"Ada","Age":36} - as ConvertTo-Json writes it, which writes $null as nothing, so it is said.</summary>
        public override string Shown(string type, string name) =>
            $"$(if ($null -eq {name}) {{ '$null' }} else {{ ConvertTo-Json -InputObject {name} -Compress -Depth 4 }})";

        /// <summary>
        /// A hashtable's item, where the file builds the hashtable with @{ }, and a pipeline that ends in Where-Object - each
        /// gives back $null when there is nothing: no such key, no item that passes the test.
        /// </summary>
        public override Documented? Library(string right, BraceCode code)
        {
            var given = Blanked(right).Trim();
            if (WhereObjectLast().IsMatch(given))
            {
                return new Documented("Where-Object gives back $null when no item passes its test.",
                    "Decide what the program should do when no item passes the test, and {check}.");
            }

            if (HashtableItem().Match(given) is not { Success: true } item) return null;

            var table = "$" + item.Groups["table"].Value;
            if (!code.Masked.Any(line => Regex.IsMatch(line, $@"^\s*{Regex.Escape(table)}\s*=\s*@\{{"))) return null;

            return new Documented($"{BraceMissingValue.Code(table)} is a hashtable, and a hashtable gives back $null for a key it does not have.",
                "Decide what the program should do when the key is not there, and {check}.");
        }

        /// <summary>The first line from <paramref name="from"/> up to the block's end that holds code, 0-based - or null.</summary>
        private static int? NextCode(IReadOnlyList<string> masked, int from, int end)
        {
            for (var index = from; index <= end && index < masked.Count; index++)
                if (masked[index].Trim().Length > 0) return index;
            return null;
        }

        /// <summary>
        /// What is between the ( of a param( - at <paramref name="opening"/> on line <paramref name="line"/>, 0-based - and its
        /// ), which may be lines further on, with the line the ) is on; or null when it does not close before the block's end,
        /// or something follows it on its line.
        /// </summary>
        private static (string Parameters, int ClosesOn)? ParamBlock(IReadOnlyList<string> masked, int line, int opening, int end)
        {
            var between = new System.Text.StringBuilder();
            var depth = 0;
            for (var index = line; index <= end && index < masked.Count; index++)
            {
                var text = masked[index];
                for (var at = index == line ? opening : 0; at < text.Length; at++)
                {
                    if (text[at] == '(') depth++;
                    else if (text[at] == ')' && --depth == 0) return text[(at + 1)..].Trim().Length == 0 ? (between.ToString(), index) : null;

                    if (index != line || at != opening) between.Append(text[at]);
                }

                between.Append('\n');
            }

            return null;
        }

        /// <summary>
        /// Each parameter's type and name: the first $name outside brackets in each part between commas - [string]$name,
        /// [Parameter(Mandatory)][int]$count = 2 - with the last [type] before it that holds no bracket of its own.
        /// </summary>
        private static List<(string Type, string Name)> Parameters(string parameters)
        {
            var found = new List<(string Type, string Name)>();
            foreach (var part in TopLevelParts(parameters))
            {
                var (depth, type, typeStart) = (0, "", -1);
                for (var index = 0; index < part.Length; index++)
                {
                    var c = part[index];
                    if (c == '[' && depth++ == 0) typeStart = index + 1;
                    else if (c == ']' && --depth == 0 && typeStart >= 0)
                    {
                        var written = part[typeStart..index];
                        if (!written.Contains('(')) type = written;
                    }
                    else if (c is '(' or '{') depth++;
                    else if (c is ')' or '}') depth--;
                    else if (depth == 0 && c == '$' && Regex.Match(part[index..], @"^\$[A-Za-z_]\w*") is { Success: true } name)
                    {
                        found.Add((type, name.Value));
                        break;
                    }
                }
            }

            return found;
        }

        /// <summary>The parts of a list between its commas that are not inside a bracket.</summary>
        private static IEnumerable<string> TopLevelParts(string list)
        {
            var (depth, start) = (0, 0);
            for (var index = 0; index <= list.Length; index++)
            {
                if (index == list.Length || list[index] == ',' && depth == 0)
                {
                    if (list[start..index].Trim().Length > 0) yield return list[start..index];
                    start = index + 1;
                }
                else if (list[index] is '(' or '[' or '{') depth++;
                else if (list[index] is ')' or ']' or '}') depth--;
            }
        }
    }
}
